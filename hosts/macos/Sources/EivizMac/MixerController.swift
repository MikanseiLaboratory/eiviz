import AppKit
import AVFoundation
import CoreAudio
import Combine
import Darwin
import EivizMixer
import EivizRemote
import Foundation
import SwiftUI
import UniformTypeIdentifiers

extension UTType {
    static let eivizSession = UTType(exportedAs: "jp.mikanseilaboratory.eiviz.session")
    static let eivizSessionExport = UTType(exportedAs: "jp.mikanseilaboratory.eiviz.session-export")
}

struct RemoteVideoItem: Hashable {
    var transport: OutputTransport
    var address: String
    var label: String

    static func == (lhs: RemoteVideoItem, rhs: RemoteVideoItem) -> Bool {
        lhs.transport == rhs.transport && lhs.address == rhs.address
    }

    func hash(into hasher: inout Hasher) {
        hasher.combine(transport)
        hasher.combine(address)
    }
}

@MainActor
final class MixerController: ObservableObject {
    @Published var session = MixerSessionData.default()
    @Published var selectedUnitId: UInt64 = 1
    @Published var selectedSceneId: UInt64?
    @Published var selectedInputId: UInt64?
    @Published var mix: Float = 0
    @Published var mixByUnit: [UInt64: Float] = [:]
    @Published var tbarLocked = false
    var tbarDragging = false
    @Published var tbarPresetIndex = 0
    @Published var status = ""
    @Published var errorText = ""
    @Published var warnText = ""
    @Published var resourceText = ""
    @Published var peaks: [UInt64: (Float, Float)] = [:]
    /// Bumped by the CoreAudio device listener so device pickers re-enumerate.
    @Published var audioDevicesRevision = 0
    @Published var overlayOn: [UInt64: Bool] = [:]
    @Published var videoFraction: Double = 0
    @Published var videoPlaying = false
    @Published var videoTitle = ""
    @Published var showSettings = false
    @Published var settingsCategory = 0
    @Published var showPreferences = false
    @Published var showAddInput = false
    @Published var editingInput: InputEntry?
    /// A Windows-only input kind is reported once per session load, not per input.
    var desktopUnsupportedNotified = false
    @Published var showMixingUnit = false
    @Published var showSceneEditor = false
    @Published var showOverlay = false
    @Published var showMultiview = false
    @Published var showMultiviewSlots = false
    @Published var showResources = false
    @Published var showLogs = false
    @Published var showConnect = false
    @Published var editingUnit: MixingUnitEntry?
    @Published var editingScene: SceneEntry?
    @Published var openMultiview: MultiviewLayout?
    @Published var expandedTransitions: Set<UUID> = []
    @Published var kindMenuGroup: [UUID: TransitionGroup] = [:]
    @Published var inputFilter = ListFilter.all
    @Published var sceneFilter = ListFilter.all
    @Published var surfaceEpoch: UInt64 = 0
    @Published var isRemote = false
    @Published var remoteConnected = false
    @Published var remoteRevision: UInt64 = 0
    @Published var remoteVideoCatalogEpoch: UInt64 = 0
    @Published var videoUnavailable = false

    var booted = false
    var pendingOpenPath: String?
    var fatalHandled = false
    var tbarLatching = false
    var meterTimer: Timer?
    var mixTimer: Timer?
    var sessionSyncTimer: Timer?
    var streamTimer: Timer?
    private var streamLogAt: Date?
    /// Live state of each RTMP destination, for the strips beside the deck.
    @Published var streamStats: [UInt64: MixerFFI.StreamDestinationStats] = [:]
    /// Revision of the control session whose Replay document the host has already adopted.
    var syncedSessionRevision: UInt64 = 0
    /// Inputs created locally that the control document has not seen yet. The sync
    /// below must keep them: the document is not the only writer, and adopting its
    /// input list wholesale used to drop every input added from the GUI.
    var pendingInputAdds: Set<UInt64> = []
    /// Counts 50 ms ticks; the HUD (and its IOKit GPU sample) updates every fifth.
    var hudTicks = 0
    /// Coalesces overlay edits (drags fire at frame rate) into one document write.
    var overlayPersistTask: Task<Void, Never>?
    /// Same coalescing for audio gain/mute drags, per input id.
    var inputPersistTasks: [UInt64: Task<Void, Never>] = [:]
    /// Coalescing for Mixing Unit bus gain/mute drags.
    var unitPersistTasks: [UInt64: Task<Void, Never>] = [:]
    @Published var previewByUnit: [UInt64: UInt64] = [:]
    @Published var programByUnit: [UInt64: UInt64] = [:]
    var inputPreviewWindows: [UInt64: NSWindow] = [:]
    var inputPreviewControllers: [UInt64: NSWindowController] = [:]
    let inputPreviewCloser = InputPreviewCloser()
    var audioInputWindows: [UInt64: NSWindow] = [:]
    var audioInputControllers: [UInt64: NSWindowController] = [:]
    let audioInputCloser = AudioInputCloser()
    var switcherWindows: [UInt64: NSWindow] = [:]
    let switcherCloser = SwitcherCloser()
    var multiviewWindows: [UInt64: NSWindow] = [:]
    let multiviewCloser = SwitcherCloser()
    /// Replay is one window pair per project, available only while a Replay input
    /// exists.
    var replayWindow: NSWindow?
    var replaySettingsWindow: NSWindow?
    let replayCloser = ReplayCloser()
    let replaySettingsCloser = ReplayCloser()
    var videoRoles: [UInt64: (program: Bool, preview: Bool)] = [:]
    var remoteHandle: Int32 = 0
    var remoteConnecting = false
    var remoteUploading = false
    var remoteReceiveIds: [UInt64: UInt64] = [:]
    var remoteReceiveKeys: [UInt64: String] = [:]
    var remoteEpoch = ""
    var remotePulledDocumentRevision: UInt64 = 0
    var remoteLiveSequence: UInt64 = 0
    var remoteLag = false
    var remoteError = ""
    var remotePreviewKey = ""
    var remoteProgramKey = ""
    var remoteMultiviewKey = ""
    var remotePreviewLive = false
    var remoteProgramLive = false
    var remoteMultiviewLive = false
    var discoveredOmt: [String] = []
    var discoveredNdi: [String] = []
    var remoteDiscoverTask: Task<Void, Never>?
    let remoteMutateGate = RemoteMutateGate()

    var selectedUnit: MixingUnitEntry {
        session.units.first { $0.id == selectedUnitId } ?? session.units[0]
    }

    /// The last render counters, so tick can compute the skip rate between samples.
    var lastRenderCounters = (rendered: UInt64(0), skipped: UInt64(0))

    private var activity: NSObjectProtocol?

    private func beginActivity() {
        guard activity == nil else { return }
        activity = ProcessInfo.processInfo.beginActivity(
            options: [.userInitiated, .idleSystemSleepDisabled],
            reason: "eiviz is running a live video mixer"
        )
    }

    private func endActivity() {
        if let activity {
            ProcessInfo.processInfo.endActivity(activity)
            self.activity = nil
        }
    }

    private var audioDeviceAddress = AudioObjectPropertyAddress(
        mSelector: kAudioHardwarePropertyDevices,
        mScope: kAudioObjectPropertyScopeGlobal,
        mElement: kAudioObjectPropertyElementMain
    )
    nonisolated(unsafe) private var audioDeviceListener: AudioObjectPropertyListenerBlock?

    /// Re-enumerates audio devices when CoreAudio reports a hot-plug. The pickers
    /// read `audioDevicesRevision`, so they refresh without reopening the sheet.
    func startAudioDeviceMonitor() {
        guard audioDeviceListener == nil else { return }
        let block: AudioObjectPropertyListenerBlock = { [weak self] _, _ in
            DispatchQueue.main.async {
                self?.audioDevicesRevision &+= 1
            }
        }
        let status = AudioObjectAddPropertyListenerBlock(
            AudioObjectID(kAudioObjectSystemObject),
            &audioDeviceAddress,
            DispatchQueue.main,
            block
        )
        if status == noErr {
            audioDeviceListener = block
        } else {
            HostLog.write("WARN", "audio device listener failed: \(status)")
        }
    }

    func stopAudioDeviceMonitor() {
        guard let block = audioDeviceListener else { return }
        AudioObjectRemovePropertyListenerBlock(
            AudioObjectID(kAudioObjectSystemObject),
            &audioDeviceAddress,
            DispatchQueue.main,
            block
        )
        audioDeviceListener = nil
    }

    func boot() {
        guard !booted else { return }
        OpenH264Library.shared.prepare()
        beginActivity()
        isRemote = HostRole.isRemote
        guard mixer_ping() == 0x4549_5649 else {
            presentError(L10n.t("error.abiMismatch"), title: L10n.t("action.Metal mixer initialization"))
            return
        }
        guard prepareProModule() else { return }
        if isRemote {
            bootRemote()
            return
        }
        guard fail(mixer_create_with_backend(GpuRenderer.metal.createAbi, 0, session.settings.masterFpsNum, session.settings.masterFpsDen), "Metal mixer initialization") else {
            return
        }
        fail(mixer_set_frame_buffer(min(8, max(1, session.settings.frameBufferFrames))), "Set frame buffer")
        fail(mixer_set_rebar_optimization(session.settings.rebarOptimizationEnabled ? 1 : 0), "Set ReBAR optimization")
        fail(mixer_set_ndi_gpu_upload(session.settings.ndiGpuUploadEnabled ? 1 : 0), "Set NDI GPU upload")
        FlipBudget.configure(session.settings.flipSwapchainLimit)
        applyBusColors()
        // Whether the API is on belongs to the session; prefs only carries it from run to
        // run. A bind failure used to leave "off" in prefs, and the listener then never
        // came back on its own, so read the session's answer before starting it.
        AppPrefs.shared.nativeApiEnabled = session.settings.nativeApiEnabled
        AppPrefs.shared.save()
        applySession()
        bumpSurfaceEpoch()
        startTimers()
        startAudioDeviceMonitor()
        booted = true
        applyVmixApi()
        publishSession()
        // Everything the control API changes bumps this revision; start from the state the
        // host just published so the first poll does not adopt its own document.
        syncedSessionRevision = MixerFFI.sessionRevision()
        updateStatus()
        openPendingSession()
        // The Pro module finished loading (or refused) after the scene's onAppear drew
        // the title, which at that moment had only the plan the empty capability probe
        // reported. Draw it again now that the plan is known.
        AppChrome.applyTitle()
    }

    private func prepareProModule() -> Bool {
        let code: Int32
        if let path = CommandLine.arguments.firstIndex(of: "--pro-module").flatMap({ index in
            CommandLine.arguments.indices.contains(index + 1) ? CommandLine.arguments[index + 1] : nil
        }) {
            code = path.withCString { mixer_pro_prepare($0) }
        } else {
            code = mixer_pro_prepare(nil)
        }
        guard code == 0 else {
            presentError(proModuleError(), title: L10n.t("action.Metal mixer initialization"))
            return false
        }
        return true
    }

    private func proModuleError() -> String {
        var buffer = [UInt8](repeating: 0, count: 1024)
        let code = buffer.withUnsafeMutableBytes { raw -> Int32 in
            guard let base = raw.baseAddress?.assumingMemoryBound(to: UInt8.self) else { return -1 }
            return mixer_pro_copy_error(base, raw.count)
        }
        let text = String(decoding: buffer.prefix { $0 != 0 }, as: UTF8.self)
        if code != 0 || text.isEmpty {
            return "Pro module failed to load."
        }
        return text
    }

    /// Reads each enabled RTMP destination's state. The control service registers the
    /// stream encoder under the gpu id namespace, which is what the stats call expects.
    func refreshStreamStats() {
        guard !isRemote else { return }
        var next: [UInt64: MixerFFI.StreamDestinationStats] = [:]
        for output in session.outputs
        where output.transport == .rtmp && output.enabled {
            let encoderId = output.streamEncoderId >= 0x0006_0000
                ? output.streamEncoderId
                : 0x0006_0000 | output.streamEncoderId
            if let state = MixerFFI.streamDestinationStats(
                encoderId: encoderId,
                destinationId: output.id
            ) {
                next[output.id] = state
            }
        }
        if next != streamStats {
            streamStats = next
        }
        // A stream that is enabled but sending nothing is the case support needs to
        // see; one line every couple of seconds names the numbers.
        if !next.isEmpty {
            let now = Date()
            if streamLogAt.map({ now.timeIntervalSince($0) >= 2 }) ?? true {
                streamLogAt = now
                for (id, state) in next {
                    HostLog.write(
                        "INFO",
                        "stream stats dest=\(id) connected=\(state.connected) frames=\(state.frames) dropped=\(state.dropped) fps=\(Double(state.fpsMilli) / 1000) bitrate=\(state.bitrate) lag=\(state.lagMs) message=\(state.message)"
                    )
                }
            }
        }
    }

    private func startTimers() {
        // The vMix API and eivizctl edit the mixer's session, not this host's copy. Poll the
        // revision and adopt the Replay document so marks and clips made from a Stream Deck
        // appear in the deck.
        sessionSyncTimer = Timer.scheduledTimer(withTimeInterval: 0.5, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.syncReplayFromMixer() }
        }
        // One shared poll feeds every stream strip; a timer owned by a view would be
        // rebuilt by the meter updates that redraw the deck dozens of times a second.
        streamTimer = Timer.scheduledTimer(withTimeInterval: 0.5, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.refreshStreamStats() }
        }
        meterTimer = Timer.scheduledTimer(withTimeInterval: 0.05, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.tick() }
        }
        mixTimer = Timer.scheduledTimer(withTimeInterval: 1.0 / 60.0, repeats: true) { [weak self] _ in
            Task { @MainActor in
                if self?.isRemote == true {
                    self?.pollRemote()
                } else {
                    ThumbPump.poll()
                    self?.syncAllUnitBuses()
                }
            }
        }
    }

    /// Adopts the Replay document the control session currently holds. Only Replay is
    /// adopted: the rest of the host's session is what the operator is editing, while Replay
    /// marks and playlists are routinely written by the vMix API and eivizctl.
    private func syncReplayFromMixer() {
        let revision = MixerFFI.sessionRevision()
        guard revision != syncedSessionRevision else { return }
        guard let data = MixerFFI.sessionJSON() else { return }
        // One decode: the session struct already carries the Replay JSON value.
        guard let decoded = try? JSONDecoder().decode(MixerSessionData.self, from: data) else {
            return
        }
        // Only after both decodes succeeded: a revision marked as synced on a failed
        // decode would never be retried, and the deck would stop adopting remote edits.
        syncedSessionRevision = revision
        let previousInputs = session.inputs
        var changed = false
        // Inputs are shared with the native API too: a Replay channel added by eivizctl has
        // to appear in the input list, or the deck cannot be opened for it. Inputs the
        // host added and has not published yet are merged back in instead of being
        // dropped: the document does not know about them.
        if decoded.inputs != session.inputs {
            let merged = Self.mergedInputs(
                document: decoded.inputs,
                local: session.inputs,
                pending: pendingInputAdds
            )
            pendingInputAdds = merged.pending
            if merged.inputs != session.inputs {
                session.inputs = merged.inputs
                changed = true
            }
        }
        if decoded.nextInputId > session.nextInputId {
            session.nextInputId = decoded.nextInputId
            changed = true
        }
        if let id = selectedInputId, !session.inputs.contains(where: { $0.id == id }) {
            selectedInputId = session.inputs.first { !$0.isBuiltin }?.id
            changed = true
        }
        let replay: JSONValue? = decoded.replay
        if replay != session.replay {
            session.replay = replay
            changed = true
        }
        if changed {
            // The API can add an Audio input, and the core has no capture thread for it:
            // attaching is the host's job. Only new or reconfigured inputs are started;
            // an input the UI already attached keeps recording.
            for input in Self.audioInputsNeedingAttach(
                inputs: session.inputs,
                previous: previousInputs
            ) {
                attach(input)
            }
            objectWillChange.send()
        }
    }

    /// Inputs to show after the control document is adopted.
    ///
    /// The document is not the only writer: an input added from this host is not in
    /// it until the host sends the mutation. Adopting the document's list wholesale
    /// used to drop every such input, which also left scene layers pointing at ids
    /// the session no longer contained. Local-only additions are kept (and stay
    /// pending) until the document contains them.
    nonisolated static func mergedInputs(
        document: [InputEntry],
        local: [InputEntry],
        pending: Set<UInt64>
    ) -> (inputs: [InputEntry], pending: Set<UInt64>) {
        let documentIds = Set(document.map(\.id))
        let localIds = Set(local.map(\.id))
        var inputs = document
        for entry in local where pending.contains(entry.id) && !documentIds.contains(entry.id) {
            inputs.append(entry)
        }
        inputs.sort { $0.id < $1.id }
        let remaining = pending.intersection(localIds).subtracting(documentIds)
        return (inputs, remaining)
    }

    /// Writes the overlay list after an edit settles. The editor changes geometry
    /// while dragging; sending every frame would replace the document far more often
    /// than it changes in practice.
    func scheduleOverlayPersist() {
        guard !isRemote else { return }
        overlayPersistTask?.cancel()
        overlayPersistTask = Task { @MainActor [weak self] in
            try? await Task.sleep(nanoseconds: 300_000_000)
            guard !Task.isCancelled, let self else { return }
            self.overlayPersistTask = nil
            _ = self.mutateLocal(MixerRemote.setOverlays(self.session.overlays))
        }
    }

    func scheduleInputPersist(_ input: InputEntry) {
        guard !isRemote else { return }
        inputPersistTasks[input.id]?.cancel()
        inputPersistTasks[input.id] = Task { @MainActor [weak self] in
            try? await Task.sleep(nanoseconds: 300_000_000)
            guard !Task.isCancelled, let self,
                  let current = self.session.inputs.first(where: { $0.id == input.id })
            else { return }
            self.inputPersistTasks[current.id] = nil
            if self.mutateLocal(MixerRemote.upsertInput(current)) {
                self.pendingInputAdds.remove(current.id)
            }
        }
    }

    func scheduleUnitPersist(_ unit: MixingUnitEntry) {
        guard !isRemote else { return }
        unitPersistTasks[unit.id]?.cancel()
        unitPersistTasks[unit.id] = Task { @MainActor [weak self] in
            try? await Task.sleep(nanoseconds: 300_000_000)
            guard !Task.isCancelled, let self,
                  let current = self.session.units.first(where: { $0.id == unit.id })
            else { return }
            self.unitPersistTasks[current.id] = nil
            _ = self.mutateLocal(MixerRemote.upsertUnit(current))
        }
    }

    private func startRemoteDiscover() {
        remoteDiscoverTask?.cancel()
        remoteDiscoverTask = Task.detached { [weak self] in
            while !Task.isCancelled {
                let omt = MixerFFI.discoverOmt()
                let ndi = MixerFFI.discoverNdi()
                await MainActor.run {
                    self?.applyDiscoveredVideo(omt: omt, ndi: ndi)
                }
                try? await Task.sleep(nanoseconds: 2_000_000_000)
            }
        }
    }

    private func applyDiscoveredVideo(omt: [String], ndi: [String]) {
        let changed = omt != discoveredOmt || ndi != discoveredNdi
        if changed {
            discoveredOmt = omt
            discoveredNdi = ndi
            remoteVideoCatalogEpoch &+= 1
        }
        guard isRemote else { return }
        if AppPrefs.shared.remoteVideoLayout == .multiview {
            if !remoteMultiviewLive {
                remoteMultiviewKey = ""
            }
            if changed || !remoteMultiviewLive {
                syncPublishedVideo()
            }
            return
        }
        if !remotePreviewLive {
            remotePreviewKey = ""
        }
        if !remoteProgramLive {
            remoteProgramKey = ""
        }
        if changed || !remotePreviewLive || !remoteProgramLive {
            syncPublishedVideo()
        }
    }

    private func bootRemote() {
        guard fail(mixer_create_with_backend(GpuRenderer.metal.createAbi, 0, 60, 1), "Metal mixer initialization") else {
            return
        }
        _ = mixer_define_generator(EIVIZ_SRC_BLACK, EIVIZ_GEN_SOLID, 0, 0, 0, 1, 0)
        FlipBudget.configure(0)
        startRemoteDiscover()
        startTimers()
        booted = true
        status = L10n.t("msg.remoteIdle")
        refreshRemoteWarn()
    }

    func connectRemote(url: String, token: String) {
        let endpoint = url.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !endpoint.isEmpty, !remoteConnecting else { return }
        if remoteHandle != 0 {
            _ = mixer_remote_close(remoteHandle)
            remoteHandle = 0
        }
        remoteConnected = false
        remotePreviewKey = ""
        remoteProgramKey = ""
        remoteMultiviewKey = ""
        remotePreviewLive = false
        remoteProgramLive = false
        remoteMultiviewLive = false
        remoteEpoch = ""
        remotePulledDocumentRevision = 0
        remoteLiveSequence = 0
        remoteConnecting = true
        // The handshake blocks for up to several seconds, so it must not run on the main actor.
        Task { [weak self] in
            let handle = await Task.detached(priority: .userInitiated) {
                MixerFFI.withCString(endpoint) { urlPtr in
                    MixerFFI.withCString(token) { tokenPtr in
                        mixer_remote_open(urlPtr, tokenPtr)
                    }
                }
            }.value
            guard let self else { return }
            self.remoteConnecting = false
            if handle <= 0 {
                self.presentError(L10n.t("msg.remoteConnectFailed"), title: L10n.t("chrome.connect"))
                self.refreshRemoteWarn()
                return
            }
            self.remoteHandle = handle
            KeychainStore.save(account: endpoint, token: token)
            AppPrefs.shared.remoteUrl = endpoint
            AppPrefs.shared.rememberRemote(endpoint)
            self.pollRemote(force: true)
            self.bumpSurfaceEpoch()
            self.refreshRemoteWarn()
        }
    }

    func disconnectRemote() {
        guard isRemote else { return }
        closeAllSwitchers()
        closeAllMultiviews()
        showOverlay = false
        if remoteHandle != 0 {
            _ = mixer_remote_close(remoteHandle)
            remoteHandle = 0
        }
        remoteConnected = false
        remotePreviewKey = ""
        remoteProgramKey = ""
        remoteMultiviewKey = ""
        remotePreviewLive = false
        remoteProgramLive = false
        remoteMultiviewLive = false
        remoteEpoch = ""
        remotePulledDocumentRevision = 0
        remoteLiveSequence = 0
        for id in remoteReceiveIds.values {
            _ = mixer_destroy_source(id)
        }
        remoteReceiveIds.removeAll()
        remoteReceiveKeys.removeAll()
        _ = mixer_destroy_source(MixerRemote.previewSourceId)
        _ = mixer_destroy_source(MixerRemote.programSourceId)
        _ = mixer_destroy_source(MixerRemote.mainMultiviewSourceId)
        bumpSurfaceEpoch()
        refreshRemoteWarn()
    }

    /// The API configuration the listeners were last configured with. A settings change
    /// that does not touch the API leaves them alone: stopping and rebinding drops every
    /// client, and the port can still look taken while the old socket closes.
    private var appliedApiRequest: String?

    /// `force` is for a mixer that was just created: nothing is listening yet, so the
    /// cached request describes an earlier mixer.
    func applyVmixApi(force: Bool = false) {
        if !force, apiRequest() == appliedApiRequest { return }
        applyHttpApi()
        applyTcpApi()
        applyNativeApi()
        // Keep what was actually configured, not what was asked for: a busy HTTP port is
        // moved to the next free one, and asking for the moved port again is not a change.
        appliedApiRequest = apiRequest()
    }

    /// Everything the three listeners are configured from, so an apply that would not
    /// change one of them can be skipped.
    private func apiRequest() -> String {
        let settings = session.settings
        let prefs = AppPrefs.shared
        return [
            "\(settings.vmixApiEnabled)",
            "\(settings.vmixApiPort)",
            settings.vmixApiUser,
            settings.vmixApiPassword,
            "\(settings.vmixTcpEnabled)",
            "\(prefs.nativeApiEnabled)",
            "\(prefs.nativeApiPort)",
            prefs.nativeApiBind,
            prefs.nativeApiRole,
            prefs.resolvedMediaDirectory,
            KeychainStore.load(account: "listen")
        ].joined(separator: "\u{1F}")
    }

    /// The mixer is gone, so its listeners went with it; the next apply has to configure
    /// them even though the request has not changed.
    func invalidateApiRequest() {
        appliedApiRequest = nil
    }

    private func applyHttpApi() {
        let settings = session.settings
        let port = settings.vmixApiPort == 0 ? 8088 : settings.vmixApiPort
        let enabled = settings.vmixApiEnabled
        let code = MixerFFI.withCString(settings.vmixApiUser) { user in
            MixerFFI.withCString(settings.vmixApiPassword) { pass in
                mixer_api_configure(enabled ? 1 : 0, port, user, pass)
            }
        }
        if code == 0 {
            return
        }
        if !enabled || code != 5 {
            _ = fail(code, "Configure vMix HTTP API")
            return
        }
        var failedPort = port
        let firstOwner = MixerFFI.listenOwnerText()
        var owner: String? = firstOwner.isEmpty ? nil : firstOwner
        if port < 65535 {
            let next = port + 1
            let retry = MixerFFI.withCString(settings.vmixApiUser) { user in
                MixerFFI.withCString(settings.vmixApiPassword) { pass in
                    mixer_api_configure(1, next, user, pass)
                }
            }
            if retry == 0 {
                session.settings.vmixApiPort = next
                if let path = MixerFFI.sessionCurrentPath(), canOverwrite(path) {
                    writeSession(to: path, export: false)
                }
                if let owner {
                    HostLog.write("WARN", "vMix HTTP API listen failed on port \(port); in use by \(owner); listening on \(next)")
                } else {
                    HostLog.write("WARN", "vMix HTTP API listen failed on port \(port); listening on \(next)")
                }
                Task { @MainActor in
                    self.showHttpListenMoved(port: port, next: next, owner: owner)
                }
                return
            }
            if retry != 5 {
                _ = fail(retry, "Configure vMix HTTP API")
                return
            }
            let retryOwner = MixerFFI.listenOwnerText()
            owner = retryOwner.isEmpty ? nil : retryOwner
            failedPort = next
        }
        session.settings.vmixApiEnabled = false
        _ = MixerFFI.withCString(settings.vmixApiUser) { user in
            MixerFFI.withCString(settings.vmixApiPassword) { pass in
                mixer_api_configure(0, failedPort, user, pass)
            }
        }
        if let owner {
            HostLog.write("WARN", "vMix HTTP API listen failed on port \(failedPort); in use by \(owner); disabled")
        } else {
            HostLog.write("WARN", "vMix HTTP API listen failed on port \(failedPort); disabled")
        }
        Task { @MainActor in
            self.showHttpListenFailed(port: failedPort, owner: owner)
        }
    }

    private func applyTcpApi() {
        let enabled = session.settings.vmixTcpEnabled
        let code = mixer_tcp_configure(enabled ? 1 : 0)
        if code == 0 {
            return
        }
        if !enabled || code != 5 {
            _ = fail(code, "Configure vMix TCP API")
            return
        }
        let ownerText = MixerFFI.tcpListenOwnerText()
        let owner = ownerText.isEmpty ? nil : ownerText
        session.settings.vmixTcpEnabled = false
        _ = mixer_tcp_configure(0)
        if let owner {
            HostLog.write("WARN", "vMix TCP API listen failed on port 8099; in use by \(owner); disabled")
        } else {
            HostLog.write("WARN", "vMix TCP API listen failed on port 8099; disabled")
        }
        Task { @MainActor in
            self.showTcpListenFailed(owner: owner)
        }
    }

    private func applyNativeApi() {
        if isRemote {
            return
        }
        let prefs = AppPrefs.shared
        let port = prefs.nativeApiPort == 0 ? 9400 : prefs.nativeApiPort
        let bind = prefs.nativeApiBind.trimmingCharacters(in: .whitespacesAndNewlines)
        let host = bind.isEmpty ? "127.0.0.1" : bind
        let enabled = prefs.nativeApiEnabled
        let token = KeychainStore.load(account: "listen")
        let role = prefs.nativeApiRole.isEmpty ? "admin" : prefs.nativeApiRole
        let media = prefs.resolvedMediaDirectory
        let code = MixerFFI.withCString(host) { hostPtr in
            MixerFFI.withCString(token) { tokenPtr in
                MixerFFI.withCString(role) { rolePtr in
                    MixerFFI.withCString(media) { mediaPtr in
                        mixer_ws_configure_owned(enabled ? 1 : 0, hostPtr, port, tokenPtr, rolePtr, mediaPtr)
                    }
                }
            }
        }
        if code == 0 {
            return
        }
        if !enabled || code != 5 {
            _ = fail(code, "Configure Protobuf WebSocket API")
            return
        }
        let ownerText = MixerFFI.wsListenOwnerText()
        let owner = ownerText.isEmpty ? nil : ownerText
        // The configured state stays as it is. Switching the API off here would hide a
        // port conflict - one the operator can clear, or that a restart clears by
        // itself - behind a setting nobody changed.
        if let owner {
            HostLog.write("WARN", "Protobuf WebSocket API listen failed on port \(port); in use by \(owner); disabled")
        } else {
            HostLog.write("WARN", "Protobuf WebSocket API listen failed on port \(port); disabled")
        }
        Task { @MainActor in
            self.showWsListenFailed(port: port, owner: owner)
        }
    }

    private func showHttpListenMoved(port: UInt32, next: UInt32, owner: String?) {
        let message = owner.map { L10n.format("msg.httpListenMovedOwner", "\(port)", $0, "\(next)") }
            ?? L10n.format("msg.httpListenMoved", "\(port)", "\(next)")
        presentError(message, title: L10n.t("settings.webApi"))
    }

    private func showHttpListenFailed(port: UInt32, owner: String?) {
        let message = owner.map { L10n.format("msg.httpListenFailedOwner", "\(port)", $0) }
            ?? L10n.format("msg.httpListenFailed", "\(port)")
        presentError(message, title: L10n.t("settings.webApi"))
    }

    private func showTcpListenFailed(owner: String?) {
        let message = owner.map { L10n.format("msg.tcpListenFailedOwner", $0) }
            ?? L10n.t("msg.tcpListenFailed")
        presentError(message, title: L10n.t("settings.webApi"))
    }

    private func showWsListenFailed(port: UInt32, owner: String?) {
        let message = owner.map { L10n.format("msg.wsListenFailedOwner", "\(port)", $0) }
            ?? L10n.format("msg.wsListenFailed", "\(port)")
        presentError(message, title: L10n.t("settings.webApi"))
    }

    func publishSession() {
        if isRemote { return }
        // The core reconciles RTMP destinations from this document, so the module must
        // already know each destination's key when the replace runs.
        syncRtmpSecrets()
        // New surfaces read the cap from here, so a master-format change in the
        // settings reaches the flip size without needing to re-create controllers.
        EivizSurfaceCap.shared.update(width: session.settings.defaultWidth, height: session.settings.defaultHeight)
        replaceRuntime()
    }

    /// Applies the session to the mixer. Returns false when the core refused the
    /// document, so a caller that promised the operator something can say so
    /// instead of closing as if it worked.
    @discardableResult
    func replaceRuntime() -> Bool {
        if isRemote { return true }
        session.selectedUnitId = selectedUnitId
        guard let json = try? SessionFile.encode(session) else { return false }
        let code = json.withUnsafeBytes { ptr in
            mixer_session_replace(ptr.bindMemory(to: UInt8.self).baseAddress, json.count, 0)
        }
        guard code == EIVIZ_OK else {
            let detail = MixerFFI.lastErrorText()
            presentError(
                detail.isEmpty ? L10n.error("Replace session", code) : detail,
                title: L10n.t("msg.sessionRefused")
            )
            return false
        }
        adoptCanonicalReplay()
        // The core starts the picture sources from the document; an Audio input is a
        // capture thread the host owns. A session restored at boot, or one whose Audio
        // input the API added, would otherwise be in the document and silent.
        attachAudioInputs()
        return true
    }

    /// Applies one session mutation to the live document.
    ///
    /// This is the way a window edits the document. Reading the document, changing it and
    /// replacing it back loses anything another writer added in between, which is why every
    /// window used to grow its own merge — in C#, in Swift and in the core — and why those
    /// merges drifted. A mutation says what changed; the core decides what that means.
    @discardableResult
    func mutateLocal(_ mutation: String) -> Bool {
        if isRemote {
            return mutateRemote(mutation)
        }
        guard let data = mutation.data(using: .utf8) else { return false }
        let code = data.withUnsafeBytes { ptr in
            mixer_session_mutate(ptr.bindMemory(to: UInt8.self).baseAddress, data.count)
        }
        guard code == EIVIZ_OK else {
            let detail = MixerFFI.lastErrorText()
            presentError(
                detail.isEmpty ? L10n.error("Mutate session", code) : detail,
                title: L10n.t("msg.sessionRefused")
            )
            return false
        }
        adoptCanonicalReplay()
        return true
    }

    /// Applies one mutation without turning a refusal into an alert. A delete of an
    /// input the control document has not been handed yet is refused with "not found",
    /// which is the publish that follows fixing, not the operator's error to read.
    @discardableResult
    func mutateLocalQuiet(_ mutation: String) -> Bool {
        if isRemote { return false }
        guard let data = mutation.data(using: .utf8) else { return false }
        let code = data.withUnsafeBytes { ptr in
            mixer_session_mutate(ptr.bindMemory(to: UInt8.self).baseAddress, data.count)
        }
        guard code == EIVIZ_OK else { return false }
        adoptCanonicalReplay()
        return true
    }

    /// The core normalizes the replay document on replace. The host keeps that copy.
    ///
    /// The snapshot is copied into the one buffer `MixerFFI.SessionSnapshotCopy`
    /// keeps, sized up only when the core says it does not fit, instead of zeroing
    /// eight megabytes before every publish.
    private func adoptCanonicalReplay() {
        guard let text = MixerFFI.SessionSnapshotCopy.json(),
              !text.isEmpty,
              let data = text.data(using: .utf8),
              let root = try? JSONDecoder().decode(JSONValue.self, from: data),
              case .object(let object) = root,
              let replay = object["replay"]
        else { return }
        // A `null` is the core saying Replay is gone: the last channel was removed and the
        // document went with it. Keeping the copy the host last had would publish the
        // deleted Replay straight back, and the core would refuse the session because a
        // Replay input cannot exist without its document.
        if case .null = replay {
            session.replay = nil
            return
        }
        session.replay = replay
    }

    func shutdown() {
        endActivity()
        remoteDiscoverTask?.cancel()
        remoteDiscoverTask = nil
        sessionSyncTimer?.invalidate()
        sessionSyncTimer = nil
        stopAudioDeviceMonitor()
        overlayPersistTask?.cancel()
        overlayPersistTask = nil
        for task in inputPersistTasks.values {
            task.cancel()
        }
        inputPersistTasks.removeAll()
        for task in unitPersistTasks.values {
            task.cancel()
        }
        unitPersistTasks.removeAll()
        mixTimer?.invalidate()
        mixTimer = nil
        meterTimer?.invalidate()
        meterTimer = nil
        closeAllInputPreviews()
        closeAllAudioInputs()
        closeAllSwitchers()
        closeReplayWindows()
        if remoteHandle != 0 {
            _ = mixer_remote_close(remoteHandle)
            remoteHandle = 0
        }
        remoteConnected = false
        remotePreviewKey = ""
        remoteProgramKey = ""
        remoteMultiviewKey = ""
        remotePreviewLive = false
        remoteProgramLive = false
        remoteMultiviewLive = false
        remoteEpoch = ""
        remotePulledDocumentRevision = 0
        remoteLiveSequence = 0
        for id in remoteReceiveIds.values {
            _ = mixer_destroy_source(id)
        }
        _ = mixer_destroy_source(MixerRemote.previewSourceId)
        _ = mixer_destroy_source(MixerRemote.programSourceId)
        _ = mixer_destroy_source(MixerRemote.mainMultiviewSourceId)
        remoteReceiveIds.removeAll()
        remoteReceiveKeys.removeAll()
        guard booted else { return }
        FlipBudget.reset()
        mixer_destroy()
        booted = false
    }

    func allocateMonitorId() -> UInt64 {
        let id = session.nextMonitorId
        session.nextMonitorId += 1
        return id
    }

    func previewSelectedInput() {
        if isRemote {
            presentError(L10n.t("msg.remoteNoInputPreview"), title: L10n.t("chrome.previewInput"))
            return
        }
        guard let id = selectedInputId,
              let input = session.inputs.first(where: { $0.id == id })
        else {
            let alert = NSAlert()
            alert.messageText = "Select an Input to preview."
            alert.alertStyle = .informational
            alert.runModal()
            return
        }
        openInputPreview(inputId: input.id, name: input.listLabel(in: session, localFiles: !isRemote))
    }

    func openInputPreview(inputId: UInt64, name: String) {
        if isRemote {
            presentError(L10n.t("msg.remoteNoInputPreview"), title: L10n.t("chrome.previewInput"))
            return
        }
        if let existing = inputPreviewWindows[inputId] {
            presentInputPreview(existing)
            return
        }
        let unit = selectedUnit
        let width = CGFloat(960)
        let height = width * CGFloat(max(1, unit.height)) / CGFloat(max(1, unit.width))
        let contentRect = NSRect(x: 0, y: 0, width: width, height: height)
        let window = InputPreviewHostWindow(
            contentRect: contentRect,
            styleMask: [.titled, .closable, .miniaturizable, .resizable],
            backing: .buffered,
            defer: false
        )
        window.title = name
        window.identifier = NSUserInterfaceItemIdentifier("input-preview-\(inputId)")
        window.contentAspect = CGFloat(max(1, unit.width)) / CGFloat(max(1, unit.height))
        window.contentView = makeInputPreviewContent(
            sourceId: inputId,
            frame: contentRect
        )
        window.isReleasedWhenClosed = false
        window.appearance = NSApp.appearance
        window.backgroundColor = EivizTheme.nsStatusBar
        window.minSize = NSSize(width: 320, height: 180)
        window.tabbingMode = .disallowed
        window.collectionBehavior = [.moveToActiveSpace, .fullScreenPrimary]
        window.setContentSize(NSSize(width: width, height: height))
        window.center()
        inputPreviewCloser.onClose = { [weak self] closedId in
            Task { @MainActor in
                self?.inputPreviewDidClose(closedId)
            }
        }
        window.delegate = inputPreviewCloser
        let controller = NSWindowController(window: window)
        inputPreviewControllers[inputId] = controller
        inputPreviewWindows[inputId] = window
        presentInputPreview(window)
    }

    private func presentInputPreview(_ window: NSWindow) {
        NSApp.activate(ignoringOtherApps: true)
        if window.isMiniaturized {
            window.deminiaturize(nil)
        }
        window.makeKeyAndOrderFront(nil)
        window.orderFrontRegardless()
    }

    func closeInputPreview(_ inputId: UInt64) {
        let window = inputPreviewWindows.removeValue(forKey: inputId)
        inputPreviewControllers.removeValue(forKey: inputId)
        window?.delegate = nil
        window?.close()
    }

    func closeAllInputPreviews() {
        for id in Array(inputPreviewWindows.keys) {
            closeInputPreview(id)
        }
    }

    private func inputPreviewDidClose(_ inputId: UInt64) {
        inputPreviewWindows.removeValue(forKey: inputId)
        inputPreviewControllers.removeValue(forKey: inputId)
    }

    func openAudioInput(_ input: InputEntry) {
        if let existing = audioInputWindows[input.id] {
            presentAudioInput(existing)
            return
        }
        let view = AudioInputSettingsView(inputId: input.id, mixer: self)
        let hosting = NSHostingView(rootView: view)
        hosting.frame = NSRect(x: 0, y: 0, width: 380, height: 220)
        let window = NSWindow(
            contentRect: hosting.frame,
            styleMask: [.titled, .closable, .miniaturizable],
            backing: .buffered,
            defer: false
        )
        window.title = L10n.format("audio.inputTitle", input.listLabel(in: session, localFiles: !isRemote))
        window.identifier = NSUserInterfaceItemIdentifier("audio-input-\(input.id)")
        window.contentView = hosting
        window.isReleasedWhenClosed = false
        window.appearance = NSApp.appearance
        window.backgroundColor = EivizTheme.nsStatusBar
        window.tabbingMode = .disallowed
        window.center()
        audioInputCloser.onClose = { [weak self] closedId in
            Task { @MainActor in
                self?.audioInputDidClose(closedId)
            }
        }
        window.delegate = audioInputCloser
        let controller = NSWindowController(window: window)
        audioInputControllers[input.id] = controller
        audioInputWindows[input.id] = window
        presentAudioInput(window)
    }

    private func presentAudioInput(_ window: NSWindow) {
        NSApp.activate(ignoringOtherApps: true)
        if window.isMiniaturized {
            window.deminiaturize(nil)
        }
        window.makeKeyAndOrderFront(nil)
    }

    func closeAudioInput(_ inputId: UInt64) {
        let window = audioInputWindows.removeValue(forKey: inputId)
        audioInputControllers.removeValue(forKey: inputId)
        window?.delegate = nil
        window?.close()
    }

    func closeAllAudioInputs() {
        for id in Array(audioInputWindows.keys) {
            closeAudioInput(id)
        }
    }

    private func audioInputDidClose(_ inputId: UInt64) {
        audioInputWindows.removeValue(forKey: inputId)
        audioInputControllers.removeValue(forKey: inputId)
    }

    func applyInputAudio(id: UInt64, units: [UInt64], gain: Float, mute: Bool) {
        guard let index = session.inputs.firstIndex(where: { $0.id == id }) else { return }
        session.inputs[index].audioUnits = session.inputs[index].kind == .mix ? [] : units
        session.inputs[index].gain = max(0, gain)
        session.inputs[index].mute = mute
        let input = session.inputs[index]
        pushInputAudio(input)
        scheduleInputPersist(input)
        if let window = audioInputWindows[id] {
            window.title = L10n.format("audio.inputTitle", input.listLabel(in: session, localFiles: !isRemote))
        }
        objectWillChange.send()
    }

    func inputFollows(_ inputId: UInt64, unit: MixingUnitEntry) -> Bool {
        if let scene = session.scenes.first(where: { $0.id == unit.programSceneId }),
           sceneCarries(scene, inputId: inputId) {
            return true
        }
        for slot in session.overlays where unit.overlaysOnAir.contains(slot.id) && slot.audioFollow {
            if slot.sourceKind == .input && slot.sceneGpuId == inputId {
                return true
            }
            if slot.sourceKind == .scene,
               let scene = session.scenes.first(where: { $0.gpuId == slot.sceneGpuId }),
               sceneCarries(scene, inputId: inputId) {
                return true
            }
        }
        return false
    }

    func clearAudioFollow(inputId: UInt64, unitId: UInt64) {
        guard let unit = session.units.first(where: { $0.id == unitId }) else { return }
        if let scene = session.scenes.first(where: { $0.id == unit.programSceneId }) {
            clearSceneFollow(scene, inputId: inputId)
        }
        var overlays = false
        for index in session.overlays.indices where unit.overlaysOnAir.contains(session.overlays[index].id) {
            let slot = session.overlays[index]
            guard slot.audioFollow else { continue }
            if slot.sourceKind == .input && slot.sceneGpuId == inputId {
                session.overlays[index].audioFollow = false
                overlays = true
            } else if slot.sourceKind == .scene,
                      let scene = session.scenes.first(where: { $0.gpuId == slot.sceneGpuId }) {
                clearSceneFollow(scene, inputId: inputId)
            }
        }
        if overlays {
            pushOverlays(unitId: unitId)
        }
        objectWillChange.send()
    }

    private func sceneCarries(_ scene: SceneEntry, inputId: UInt64) -> Bool {
        scene.layers.contains { $0.audioFollow && ($0.inputId == inputId || nestedCarries($0.inputId, inputId: inputId)) }
    }

    private func nestedCarries(_ sourceId: UInt64, inputId: UInt64) -> Bool {
        guard let scene = session.scenes.first(where: { $0.gpuId == sourceId }) else { return false }
        return scene.layers.contains { $0.audioFollow && $0.inputId == inputId }
    }

    private func clearSceneFollow(_ scene: SceneEntry, inputId: UInt64) {
        guard let index = session.scenes.firstIndex(where: { $0.id == scene.id }) else { return }
        var changed = false
        for layerIndex in session.scenes[index].layers.indices {
            let layer = session.scenes[index].layers[layerIndex]
            guard layer.audioFollow else { continue }
            if layer.inputId == inputId {
                session.scenes[index].layers[layerIndex].audioFollow = false
                changed = true
            } else if nestedCarries(layer.inputId, inputId: inputId),
                      let nested = session.scenes.first(where: { $0.gpuId == layer.inputId }) {
                clearSceneFollow(nested, inputId: inputId)
                changed = true
            }
        }
        if changed, let updated = session.scenes.first(where: { $0.id == scene.id }) {
            pushScene(updated)
        }
    }

    /// Applies a Mixing Unit bus level. `persist` is false while a fader is dragged;
    /// the document is written once the drag ends.
    func applyUnitBusAudio(unitId: UInt64, gain: Float, mute: Bool, persist: Bool) {
        guard let index = session.units.firstIndex(where: { $0.id == unitId }) else { return }
        session.units[index].audio.gain = max(0, gain)
        session.units[index].audio.mute = mute
        let unit = session.units[index]
        if isRemote {
            if persist {
                _ = mutateRemote(MixerRemote.upsertUnit(unit))
            }
            return
        }
        _ = mixer_audio_set_bus_gain(unit.id, max(0, unit.audio.gain), unit.audio.mute ? 1 : 0)
        if persist {
            scheduleUnitPersist(unit)
        }
    }

    func pushInputAudio(_ input: InputEntry) {
        let units = input.kind == .mix ? [] : input.audioUnits
        units.withUnsafeBufferPointer { buffer in
            if isRemote {
                _ = mixer_remote_audio_set_input(
                    remoteHandle,
                    input.id,
                    buffer.baseAddress,
                    UInt32(units.count),
                    max(0, input.gain),
                    input.mute ? 1 : 0
                )
            } else {
                _ = mixer_audio_set_input(
                    input.id,
                    buffer.baseAddress,
                    UInt32(units.count),
                    max(0, input.gain),
                    input.mute ? 1 : 0
                )
            }
        }
    }

    func applySession() {
        if isRemote { return }
        session.mergeTagCatalogs()
        session.assignMonitors()
        replaceRuntime()
        applyStoredBuses()
        selectedUnitId = session.selectedUnitId == 0 ? (session.units.first?.id ?? 1) : session.selectedUnitId
        let previewId = session.units.first { $0.id == selectedUnitId }?.previewSceneId ?? 0
        selectedSceneId = previewId != 0 ? previewId : session.scenes.first?.id
        applyVmixApi()
    }

    private func applyStoredBuses() {
        for unit in session.units {
            let previewId = unit.previewSceneId != 0
                ? unit.previewSceneId
                : (session.scenes.first?.id ?? 0)
            let programId = unit.programSceneId != 0
                ? unit.programSceneId
                : (session.scenes.count > 1 ? session.scenes[1].id : previewId)
            let preview = session.scenes.first { $0.id == previewId }?.gpuId ?? 0
            let program = session.scenes.first { $0.id == programId }?.gpuId ?? preview
            var state = currentState(unit.id)
            state.preview_source = preview
            state.program_source = program
            fail(mixer_unit_set_state(unit.id, &state), "Restore buses")
            applyBusSources(unitId: unit.id, preview: preview, program: program)
        }
    }

    func captureSceneBuses() {
        for index in session.units.indices {
            let id = session.units[index].id
            if let gpu = previewByUnit[id],
               let scene = session.scenes.first(where: { $0.gpuId == gpu })
            {
                session.units[index].previewSceneId = scene.id
            }
            if let gpu = programByUnit[id],
               let scene = session.scenes.first(where: { $0.gpuId == gpu })
            {
                session.units[index].programSceneId = scene.id
            }
        }
    }

    func pushAudio() {
        if isRemote { return }
        for unit in session.units {
            MixerFFI.withCString(unit.audio.deviceId) { device in
                _ = mixer_audio_unit_bus_set(
                    unit.id,
                    unit.audio.deviceKind.rawUInt,
                    device,
                    unit.audio.mapLeft,
                    unit.audio.mapRight
                )
            }
            _ = mixer_audio_set_bus_gain(unit.id, max(0, unit.audio.gain), unit.audio.mute ? 1 : 0)
            _ = mixer_audio_set_unit_link(unit.id, unit.audioLink.rawUInt)
        }
        MixerFFI.withCString(session.headphone.deviceId) { device in
            _ = mixer_audio_headphone_set(
                session.headphone.deviceKind.rawUInt,
                device,
                session.headphone.mapLeft,
                session.headphone.mapRight
            )
        }
        for input in session.inputs {
            pushInputAudio(input)
        }
        _ = mixer_audio_set_headphone_cue(selectedUnitId)
        _ = mixer_audio_set_headphone_copy_monitor(session.headphoneCopyMonitor ? 1 : 0)
        _ = mixer_audio_set_headphone_listen(session.headphoneListenKind, session.headphoneListenId)
    }

    func toggleHeadphoneListen(kind: UInt32, id: UInt64) {
        if session.headphoneListenKind == kind && session.headphoneListenId == id {
            session.headphoneListenKind = 0
            session.headphoneListenId = 0
        } else {
            session.headphoneListenKind = kind
            session.headphoneListenId = id
        }
        if !isRemote {
            _ = mixer_audio_set_headphone_listen(session.headphoneListenKind, session.headphoneListenId)
        }
        objectWillChange.send()
    }

}


final class AudioInputCloser: NSObject, NSWindowDelegate {
    var onClose: ((UInt64) -> Void)?

    func windowWillClose(_ notification: Notification) {
        guard let window = notification.object as? NSWindow,
              let raw = window.identifier?.rawValue,
              raw.hasPrefix("audio-input-"),
              let inputId = UInt64(raw.dropFirst("audio-input-".count))
        else { return }
        onClose?(inputId)
    }
}

final class InputPreviewCloser: NSObject, NSWindowDelegate {
    var onClose: ((UInt64) -> Void)?

    func windowWillClose(_ notification: Notification) {
        guard let window = notification.object as? NSWindow,
              let raw = window.identifier?.rawValue,
              raw.hasPrefix("input-preview-"),
              let inputId = UInt64(raw.dropFirst("input-preview-".count))
        else { return }
        onClose?(inputId)
    }

    func windowWillResize(_ sender: NSWindow, to frameSize: NSSize) -> NSSize {
        guard let window = sender as? InputPreviewHostWindow,
              !window.styleMask.contains(.fullScreen),
              let content = window.contentView
        else { return frameSize }
        let extraW = window.frame.width - content.bounds.width
        let extraH = window.frame.height - content.bounds.height
        let contentW = max(320, frameSize.width - extraW)
        let contentH = contentW / max(0.1, window.contentAspect)
        return NSSize(width: contentW + extraW, height: contentH + extraH)
    }
}

final class RemoteMutateGate: @unchecked Sendable {
    let lock = NSLock()
    var revision: UInt64 = 0

    func mutate(handle: Int32, json: String) -> (code: Int32, revision: UInt64) {
        lock.lock()
        defer { lock.unlock() }
        let expected = revision
        let code = MixerRemote.mutate(handle, json, expected: expected)
        let statusJson = MixerRemote.status(handle)
        var nextRevision = expected
        if let data = statusJson.data(using: .utf8),
           let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any]
        {
            if let value = root["documentRevision"] as? NSNumber, value.uint64Value != 0 {
                nextRevision = value.uint64Value
            } else if let value = root["revision"] as? NSNumber {
                nextRevision = value.uint64Value
            }
        }
        revision = nextRevision
        return (code, nextRevision)
    }

    func note(_ value: UInt64) {
        lock.lock()
        defer { lock.unlock() }
        if value > revision {
            revision = value
        }
    }
}

final class SwitcherCloser: NSObject, NSWindowDelegate {
    var onClose: ((UInt64) -> Void)?

    func windowWillClose(_ notification: Notification) {
        guard let window = notification.object as? NSWindow,
              let raw = window.identifier?.rawValue
        else { return }
        if raw.hasPrefix("switcher-"), let unitId = UInt64(raw.dropFirst("switcher-".count)) {
            onClose?(unitId)
        } else if raw.hasPrefix("multiview-"), let id = UInt64(raw.dropFirst("multiview-".count)) {
            onClose?(id)
        }
    }
}

