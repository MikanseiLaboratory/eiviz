import AppKit
import Combine
import EivizMixer
import SwiftUI
// `UTType.mpeg4Movie`, for the export save panel. AppKit does not re-export it.
import UniformTypeIdentifiers

/// Live replay operator surface. Mark In/Out and the transport sit at the bottom,
/// the angle multiview and the event/playlist lists fill the middle, and the
/// recording timecode stays visible.
struct ReplayView: View {
    @EnvironmentObject private var mixer: MixerController

    @State private var document: ReplayDocument?
    @State private var loadedJson = ""
    @State private var channel: UInt32 = 0
    /// Where the channel is: at the live edge or in recorded material, and whether it is
    @State private var transport = ReplayTransportState.atEdge
    /// When the mixer's own play state may be read back again. The deck trusts its own
    /// answer until then, because the mixer reports a start a frame or two late.
    @State private var settleUntil: Date?
    @State private var speedMilli: Int32 = 1000
    /// Whether the channel loops its playlist. The mixer owns it; this mirrors it.
    @State private var looping = false
    /// Whether the last clip keeps running past its out point. Also the mixer's; mirrored.
    @State private var holdLast = false
    /// A scratch playback is following the recording edge while the recorder runs.
    @State private var chasing = false
    @State private var inFrame: UInt64?
    /// Marked out point. Kept so the operator can read back what was marked.
    @State private var outFrame: UInt64?
    /// True between Mark In and Mark Out. The mark itself stays on screen after it
    /// is taken, so this, not `inFrame`, decides whether Mark Out may run.
    @State private var markOpen = false
    @State private var stats: EivizReplayStats?
    @State private var selectedEvent: UInt64?
    @State private var selectedClip: String?
    /// Default transition for clips added later.
    @State private var defaultKind = "Cut"
    @State private var defaultTiming = "Overwrap"
    @State private var defaultFrames = "0"
    /// Export: the same recordings, written to MP4 with the OS encoder.
    @State private var exportMode = "Clip"
    @State private var exportCodec = "H264"
    @State private var exportPath = ""
    /// The files an export writes and the progress it reports.
    @StateObject private var exporter = ReplayExportRunner()
    /// Recording health: where the frames went.
    @State private var health = ""
    @State private var status = ""
    /// Recorded waveform of the angle being watched.
    /// Monitor per angle, so each angle scene has somewhere to present.
    @State private var angleMonitors: [UInt32: UInt64] = [:]
    /// Angles the surface budget could not take on, so their tiles show the limit
    /// overlay instead of a black box that reads as a broken camera.
    /// Show every angle as a live picture instead of the selected one, the way the
    /// Windows deck's Multiview does.
    @State private var multiview = false
    /// Monitor ids of the deck's output and live-input pictures.
    @State private var outputMonitor: UInt64 = 0
    @State private var liveMonitor: UInt64 = 0
    @State private var peakMins: [Float] = []
    @State private var peakMaxes: [Float] = []
    /// Buckets the mixer evicted, so the first bucket on screen is this many into
    /// the recording. The marks are placed with it.
    @State private var peakDropped: UInt32 = 0
    /// Seconds of waveform to show; zero shows every bucket the store still holds.
    @State private var waveformSeconds: Double = 30
    @State private var jogValue: Double = 0
    @State private var showExport = false
    @State private var markLastSeconds = "10"
    @State private var clipOrder = "Append"
    @State private var playingClipUid: String?
    /// Event row created at Mark In. Mark Out fills this row instead of appending a
    /// second event, matching the Windows deck's open clip.
    @State private var openEventId: UInt64?
    /// The channel's playhead, as the mixer reports it. This is what the seek bar moves;
    /// the recording head is where the recorder is writing and must not drive the bar.
    @State private var playheadFrame: UInt64 = 0
    /// The out point of the clip the channel is playing, so "remaining in clip" does not
    /// depend on a Mark Out the operator may not have taken.
    @State private var channelOutFrame: UInt64 = 0
    /// While the operator drags the bar the engine has not moved yet, so the drag value
    /// owns the bar until the seek lands.
    @State private var scrubFrame: Double?
    /// When the current drag/keyboard seek started. A seek that the engine never
    /// reports back (a clamped target, a dropped transport command) must not pin the
    /// thumb forever; after this grace the engine's own position owns the bar again.
    @State private var scrubSince: Date?
    /// Throttle for live seeks while the thumb is still being dragged.
    @State private var lastScrubSeek = Date.distantPast
    /// Throttle for waveform drags: each 100 ms of the swipe moves the picture.
    @State private var lastWaveformSeek = Date.distantPast
    /// Playhead when a waveform swipe started; a swipe is relative movement, not an
    /// absolute jump to wherever the pointer landed.
    @State private var waveformDragStart: UInt64?
    @State private var waveformDragWindow: Double = 0
    @State private var sliderEditing = false
    /// The deck opens on the first recorded frame when the channel is idle. Set once
    /// per channel so a later tick does not undo an operator's seek.
    @State private var didInitialSeek = false

    /// Read once per tick and cached: rows read the recording uuid and the angle
    /// ranges, and the state line reads the missing-file count. A per-row FFI round
    /// trip and a disk stat per cell used to land inside the table's render.
    @State private var recordingUuid = ""
    @State private var angleRanges: [UInt32: (first: UInt64, last: UInt64)] = [:]
    @State private var missingRecordings = 0

    @State private var tick = Timer.publish(every: 0.2, on: .main, in: .common).autoconnect()

    var body: some View {
        VStack(spacing: 8) {
            deckHeader
            deckPictures
            deckLists
            deckTransport
        }
        .padding(10)
        .frame(minWidth: 1280, minHeight: 720)
        .onAppear { load() }
        .onReceive(tick) { _ in refresh() }
        .onChange(of: channel) { _, _ in
            // A different channel has its own playhead; carrying the last one over made
            // the slider and the readouts describe a channel that is no longer selected.
            scrubFrame = nil
            scrubSince = nil
            playheadFrame = 0
            channelOutFrame = 0
            playingClipUid = nil
            openEventId = nil
            selectedClip = nil
            selectedEvent = nil
            didInitialSeek = false
            chasing = false
            transport = .atEdge
        }
        // Clicking an event previews its first frame. The seek bar and the playhead
        // readout follow the same click instead of describing the previous position.
        .onChange(of: selectedEvent) { _, id in
            guard let id,
                  let event = document?.events.first(where: { $0.id == id })
            else { return }
            previewEvent(event)
        }
        // A clip row is the operator pointing at a clip: cue it so Play starts that
        // clip, and put the bar on its first frame now.
        .onChange(of: selectedClip) { _, uid in
            guard let uid, let clip = clips.first(where: { $0.uid == uid }) else { return }
            cue(clip)
        }
    }

    // MARK: - Windows deck layout

    private var deckHeader: some View {
        HStack(spacing: 8) {
            Text(L10n.t("replay.channel"))
                .font(.system(size: 11))
                .foregroundStyle(Color(white: 0.54))
            Picker("", selection: $channel) {
                ForEach(channels) { item in Text(item.label).tag(item.index) }
            }
            .labelsHidden()
            .frame(width: 110, height: 30)
            Picker("", selection: Binding(
                get: { channelInfo?.decodeBackend ?? "Auto" },
                set: { setDecodeBackend($0) }
            )) {
                Text(L10n.t("replay.decodeAuto")).tag("Auto")
                Text(L10n.t("replay.decodeGpu")).tag("Gpu")
                Text(L10n.t("replay.decodeCpu")).tag("Cpu")
            }
            .labelsHidden()
            .frame(width: 92, height: 30)
            .help(L10n.t("replay.decodeBackendHelp"))
            Divider().frame(height: 24)
            Text(stateText)
                .font(.system(size: 14, weight: .bold))
                .foregroundStyle(isRecording ? Color.red : EivizTheme.text)
            Spacer(minLength: 8)
            HStack(spacing: 6) {
                Text(L10n.t("replay.recordTc"))
                    .font(.system(size: 11))
                    .foregroundStyle(Color(white: 0.54))
                Text(ReplayTime.timecode(recordingHead, fps))
                    .font(.system(size: 16, design: .monospaced))
                    .foregroundStyle(Color(red: 0.49, green: 0.82, blue: 0.29))
            }
            .padding(.horizontal, 6)
            .padding(.vertical, 2)
            .background(Color.black.opacity(0.22))
            .clipShape(RoundedRectangle(cornerRadius: 3))
            .layoutPriority(2)
            Text(String(format: "%.2f fps", ReplayTime.rate(fps)))
                .font(.system(size: 11))
                .foregroundStyle(Color(white: 0.54))
            Button(L10n.t("replay.openSetup")) { mixer.openReplaySettings() }
                .frame(minWidth: 130, minHeight: 30)
                .layoutPriority(2)
        }
    }

    /// The frame the recorder is on. The test store reports the recording store's head in
    /// last_frame and leaves recording_frame at zero, so the deck reads whichever is ahead.
    private var recordingHead: UInt64 {
        max(stats?.recording_frame ?? 0, stats?.last_frame ?? 0)
    }

    /// What the deck's monitors present at. Zero in the session means "follow the
    /// project default", exactly as the Windows settings window describes it.
    private var deckPresentInterval: UInt32 {
        let settings = mixer.session.settings
        let interval = settings.replayPresentInterval == 0
            ? settings.defaultPresentInterval
            : settings.replayPresentInterval
        return max(1, min(8, interval))
    }

    /// The whole recording, never the clip or event that happens to be on air: the bar
    /// is the timeline the operator seeks on, so its scale must not shrink while the
    /// channel is playing something shorter than the recording.
    private var seekRange: ClosedRange<Double> {
        if let angle = activeAngle,
           let range = mixer.replayAngleRange(angle.id),
           range.last > range.first {
            let upper = ReplayDeckMath.seekUpper(
                last: range.last,
                playhead: playheadFrame,
                recordingHead: recordingHead)
            return Double(range.first)...Double(upper)
        }
        let upper = ReplayDeckMath.seekUpper(
            last: stats?.last_frame ?? 1,
            playhead: playheadFrame,
            recordingHead: recordingHead)
        return 0...Double(upper)
    }

    private var seekTotalFrame: UInt64 {
        UInt64(max(0, seekRange.upperBound.rounded()))
    }

    private var displayPlayhead: UInt64 {
        scrubFrame.map { UInt64(max(0, $0.rounded())) } ?? playheadFrame
    }

    /// The bar follows the channel's own position, including while a clip or an event
    /// plays. A seek holds the bar only until the engine reports that frame, or until
    /// playback has moved past it; after that the engine owns the bar again. This must
    /// not wait on the Slider's editing flag: a flag left true used to keep `scrubFrame`
    /// forever and the whole bar stopped following the picture.
    private func syncPlayhead(reported: UInt64) {
        if let target = scrubFrame {
            let landed = ReplayDeckMath.seekLanded(reported: reported, target: target)
            let passed = Double(reported) > target + 1
            let expired = scrubSince.map { Date().timeIntervalSince($0) > 0.8 } ?? true
            guard landed || passed || expired else { return }
            scrubFrame = nil
            scrubSince = nil
        }
        playheadFrame = reported
    }

    private var deckPictures: some View {
        HStack(alignment: .top, spacing: 8) {
            VStack(alignment: .leading, spacing: 4) {
                HStack {
                    Text(L10n.t("replay.liveInput"))
                        .font(.system(size: 12, weight: .bold))
                        .foregroundStyle(Color(white: 0.78))
                    Spacer()
                    Button(L10n.t("replay.multiview")) { multiview.toggle() }
                        .controlSize(.small)
                        .tint(multiview ? .green : nil)
                }
                Group {
                    if multiview {
                        angleMultiview
                    } else {
                        livePicture
                    }
                }
                .frame(maxWidth: .infinity)
                Text(liveCaption)
                    .font(.system(size: 11))
                    .foregroundStyle(Color(white: 0.69))
                    .lineLimit(1)
                angleRow
            }
            .frame(maxWidth: .infinity)
            VStack(alignment: .leading, spacing: 4) {
                Text(L10n.t("replay.output"))
                    .font(.system(size: 12, weight: .bold))
                    .foregroundStyle(Color(white: 0.78))
                outputPicture
                Text(outputCaption)
                    .font(.system(size: 11))
                    .foregroundStyle(Color(white: 0.69))
                    .lineLimit(1)
            }
            .frame(maxWidth: .infinity)
        }
    }

    private var livePicture: some View {
        Group {
            if liveMonitor != 0, let angle = activeAngle {
                MetalPreviewRepresentable(
                    role: .monitor(monitorId: liveMonitor, sourceId: angle.liveSourceId),
                    presentInterval: deckPresentInterval
                )
                .aspectRatio(16.0 / 9.0, contentMode: .fit)
                .background(Color.black)
            } else {
                Color.black.aspectRatio(16.0 / 9.0, contentMode: .fit)
            }
        }
        .overlay(RoundedRectangle(cornerRadius: 4).stroke(EivizTheme.stroke))
    }

    private var outputPicture: some View {
        Group {
            if outputMonitor != 0, channelSource != 0 {
                MetalPreviewRepresentable(
                    role: .monitor(monitorId: outputMonitor, sourceId: channelSource),
                    presentInterval: deckPresentInterval
                )
                .aspectRatio(16.0 / 9.0, contentMode: .fit)
                .background(Color.black)
            } else {
                Color.black.aspectRatio(16.0 / 9.0, contentMode: .fit)
            }
        }
        .overlay(RoundedRectangle(cornerRadius: 4).stroke(EivizTheme.stroke))
    }

    private var angleRow: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 6) {
                ForEach(Array(angles.enumerated()), id: \.element.id) { index, angle in
                    let selected = (document?.activeAngleId ?? 0) == angle.id
                    Button {
                        selectAngle(angle.id)
                    } label: {
                        ZStack(alignment: .bottomLeading) {
                            if let monitor = angleMonitors[angle.id], monitor != 0 {
                                MetalPreviewRepresentable(
                                    role: .monitor(monitorId: monitor, sourceId: angle.liveSourceId),
                                    presentInterval: deckPresentInterval
                                )
                                .frame(width: 76, height: 40)
                                .clipped()
                                .allowsHitTesting(false)
                            } else {
                                Color.black
                            }
                            Text("\(index + 1)")
                                .font(.system(size: 11, weight: .bold))
                                .foregroundStyle(.white)
                                .padding(.horizontal, 3)
                                .background(Color.black.opacity(0.55))
                        }
                        .frame(width: 76, height: 40)
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .contentShape(Rectangle())
                    .overlay(
                        RoundedRectangle(cornerRadius: 4)
                            .stroke(selected ? Color.green : EivizTheme.stroke,
                                    lineWidth: selected ? 2 : 1)
                    )
                    .help("\(index + 1): \(angle.label)")
                }
            }
            .padding(.vertical, 2)
        }
        .frame(height: 48)
    }

    private var deckLists: some View {
        HStack(alignment: .top, spacing: 8) {
            eventList
                .frame(minWidth: 360, maxWidth: .infinity, alignment: .topLeading)
            playlist
                .frame(minWidth: 520, maxWidth: .infinity, alignment: .topLeading)
        }
        .frame(maxHeight: .infinity)
    }

    private var deckTransport: some View {
        VStack(spacing: 6) {
            HStack(spacing: 6) {
                Text(L10n.t("replay.defaultTransition"))
                    .font(.system(size: 11))
                    .foregroundStyle(Color(white: 0.54))
                Picker("", selection: $defaultKind) {
                    ForEach(["Cut", "Dissolve"], id: \.self) { kind in
                        Text(ReplayTransitionInfo.displayName(kind)).tag(kind)
                    }
                }
                .labelsHidden()
                .frame(width: 104, height: 26)
                .onChange(of: defaultKind) { _, _ in applyDefaultTransition() }
                Picker("", selection: $defaultTiming) {
                    Text(L10n.t("replay.timingOverwrap")).tag("Overwrap")
                    Text(L10n.t("replay.timingAdditive")).tag("Additive")
                }
                .labelsHidden()
                .frame(width: 130, height: 26)
                .onChange(of: defaultTiming) { _, _ in applyDefaultTransition() }
                TextField("", text: $defaultFrames)
                    .frame(width: 48, height: 26)
                    .onSubmit { applyDefaultTransition() }
                Text(L10n.t("replay.transitionFrames"))
                    .font(.system(size: 11))
                    .foregroundStyle(Color(white: 0.54))
                Spacer()
                clipTagPanel
            }
            HStack(spacing: 8) {
                Slider(
                    value: Binding(
                        get: { scrubFrame ?? Double(playheadFrame) },
                        set: {
                            scrubFrame = $0
                            scrubSince = Date()
                            // A drag is a scrub, not a preview that waits for the
                            // release. Seek while the thumb is held, at 10 Hz, so the
                            // picture follows the hand without flooding the mixer.
                            guard sliderEditing,
                                  Date().timeIntervalSince(lastScrubSeek) >= 0.1
                            else { return }
                            lastScrubSeek = Date()
                            let frame = UInt64(max(0, $0.rounded()))
                            seekWhole(to: frame, keepPlaying: transport.playing)
                        }
                    ),
                    in: seekRange
                ) { editing in
                    sliderEditing = editing
                    if editing {
                        lastScrubSeek = Date.distantPast
                        return
                    }
                    guard let target = scrubFrame else { return }
                    let frame = UInt64(max(0, target.rounded()))
                    playheadFrame = frame
                    // Keep showing the drop point while the mixer catches up, then let
                    // the engine's position own the bar again. A drag while the channel
                    // is advancing seeks without stopping it.
                    seekWhole(to: frame, keepPlaying: transport.playing)
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.8) {
                        // A held thumb has not stopped being dragged just because it
                        // stopped moving for a moment.
                        guard !sliderEditing else { return }
                        if let current = scrubFrame, abs(current - target) < 0.5 {
                            scrubFrame = nil
                        }
                    }
                }
                .help(L10n.t("replay.seekWholeHint"))
                // Keyboard arrows change a Slider's value without starting an edit, so the
                // end-of-drag callback never runs. Commit those changes here.
                .onChange(of: scrubFrame) { _, value in
                    guard !sliderEditing, let value else { return }
                    scrubSince = Date()
                    let frame = UInt64(max(0, value.rounded()))
                    playheadFrame = frame
                    seekWhole(to: frame, keepPlaying: transport.playing)
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.8) {
                        guard !sliderEditing else { return }
                        if let current = scrubFrame, abs(current - value) < 0.5 {
                            scrubFrame = nil
                        }
                    }
                }
                // The bar's two numbers: where the picture is now, and how long the
                // whole recording is. Both stay the recording's scale while a shorter
                // clip is on air.
                HStack(spacing: 0) {
                    Text(ReplayTime.timecode(displayPlayhead, fps))
                        .foregroundStyle(Color(red: 0.49, green: 0.82, blue: 0.29))
                    Text(" / ")
                        .foregroundStyle(Color(white: 0.54))
                    Text(ReplayTime.timecode(seekTotalFrame, fps))
                        .foregroundStyle(Color(white: 0.69))
                }
                .font(.system(size: 11, design: .monospaced))
                .fixedSize()
                .help(L10n.t("replay.seekWholeHint"))
                Button(L10n.t("replay.jumpLive")) { live() }
                    .frame(minWidth: 130, minHeight: 26)
                    .help(L10n.t("replay.jumpLiveHint"))
            }
            HStack(spacing: 8) {
                Text(L10n.t("replay.waveformRange"))
                    .font(.caption)
                    .foregroundStyle(EivizTheme.dim)
                Picker("", selection: $waveformSeconds) {
                    Text("10 s").tag(10.0)
                    Text("30 s").tag(30.0)
                    Text("60 s").tag(60.0)
                    Text("5 min").tag(300.0)
                }
                .labelsHidden()
                .frame(width: 110)
            }
            waveform
                .frame(height: 48)
                .accessibilityElement()
                .accessibilityLabel(L10n.t("replay.waveformSeek"))
            HStack(spacing: 12) {
                transportReadout(
                    L10n.t("replay.playhead"),
                    ReplayTime.timecode(displayPlayhead, fps),
                    color: Color(red: 0.49, green: 0.82, blue: 0.29)
                )
                transportReadout(L10n.t("replay.remainingInClip"), remainingClipText)
                transportReadout(L10n.t("replay.remainingInPlaylist"), remainPlaylistText)
                transportReadout(
                    L10n.t("replay.in"),
                    inFrame.map { ReplayTime.timecode($0, fps) } ?? "--:--:--:--",
                    color: .orange
                )
                transportReadout(
                    L10n.t("replay.out"),
                    outFrame.map { ReplayTime.timecode($0, fps) } ?? "--:--:--:--",
                    color: .orange
                )
                transportReadout(L10n.t("replay.duration"), markDuration)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            VStack(alignment: .leading, spacing: 10) {
                HStack(alignment: .bottom, spacing: 12) {
                    transportCluster(L10n.t("replay.groupTransport")) {
                        Button {
                            record(!isRecording)
                        } label: {
                            HStack(spacing: 6) {
                                Circle()
                                    .fill(isRecording
                                        ? Color.red
                                        : Color(red: 0.88, green: 0.32, blue: 0.32))
                                    .frame(width: 9, height: 9)
                                Text(isRecording ? L10n.t("replay.stop") : L10n.t("replay.record"))
                                    .fontWeight(.semibold)
                            }
                        }
                        .frame(minWidth: 90, minHeight: 32)
                        .help(L10n.t("replay.recordHint"))
                        Button { live() } label: {
                            HStack(spacing: 5) {
                                Image(systemName: "dot.radiowaves.left.and.right")
                                    .font(.system(size: 11, weight: .semibold))
                                Text(L10n.t("replay.live"))
                                    .font(.system(size: 11, weight: transport.live ? .bold : .regular))
                            }
                            .foregroundStyle(transport.live ? Color.white : Color(white: 0.72))
                            .frame(width: 66, height: 32)
                            .background(
                                RoundedRectangle(cornerRadius: 6)
                                    .fill(transport.live
                                        ? Color(red: 0.18, green: 0.49, blue: 0.20)
                                        : EivizTheme.button)
                            )
                            .overlay(RoundedRectangle(cornerRadius: 6)
                                .stroke(EivizTheme.stroke, lineWidth: 1))
                        }
                        .buttonStyle(.plain)
                        .keyboardShortcut("l", modifiers: [])
                        .help(L10n.t("replay.jumpLiveHint"))
                        Button(L10n.t("replay.cue")) { cueReady() }
                            .keyboardShortcut("c", modifiers: [])
                            .frame(minWidth: 62, minHeight: 32)
                            .help(L10n.t("replay.cueHint"))
                            .disabled(clips.isEmpty)
                        Button { togglePlay() } label: {
                            HStack(spacing: 5) {
                                Image(systemName: transport.playing ? "pause.fill" : "play.fill")
                                    .font(.system(size: 10))
                                Text(L10n.t(transport.playing ? "replay.pause" : "replay.play"))
                            }
                        }
                        .keyboardShortcut(.space, modifiers: [])
                        .frame(minWidth: 78, minHeight: 32)
                        Button { step(-1) } label: {
                            Image(systemName: "backward.frame.fill")
                        }
                        .keyboardShortcut(.leftArrow, modifiers: [])
                        .frame(width: 38, height: 32)
                        .help(L10n.t("replay.stepBackHint"))
                        Button { step(1) } label: {
                            Image(systemName: "forward.frame.fill")
                        }
                        .keyboardShortcut(.rightArrow, modifiers: [])
                        .frame(width: 38, height: 32)
                        .help(L10n.t("replay.stepForwardHint"))
                    }
                    transportCluster(L10n.t("replay.speed")) {
                        speedButton(250, "25%")
                        speedButton(500, "50%")
                        speedButton(750, "75%")
                        speedButton(1000, "100%")
                        Divider()
                            .frame(height: 24)
                            .overlay(EivizTheme.stroke)
                        Text("JOG")
                            .font(.system(size: 9, weight: .semibold))
                            .tracking(0.8)
                            .foregroundStyle(EivizTheme.dim)
                        Slider(value: $jogValue, in: -30...30, step: 1) { editing in
                            if !editing {
                                jog(Int(jogValue.rounded()))
                                jogValue = 0
                            }
                        }
                        .frame(width: 92)
                    }
                    Spacer(minLength: 0)
                }
                HStack(alignment: .bottom, spacing: 12) {
                    transportCluster(L10n.t("replay.groupMarks")) {
                        Button(L10n.t("replay.markIn")) { markIn() }
                            .keyboardShortcut("i", modifiers: [])
                            .tint(inFrame != nil ? .orange : nil)
                            .frame(width: 80, height: 32)
                        Button(L10n.t("replay.markOut")) { markOut() }
                            .keyboardShortcut("o", modifiers: [])
                            .tint(outFrame != nil ? .orange : nil)
                            .frame(width: 80, height: 32)
                            .disabled(!markOpen)
                        Button(L10n.t("replay.cancelMark")) { cancelMark() }
                            .frame(width: 66, height: 32)
                        TextField("", text: $markLastSeconds)
                            .frame(width: 38, height: 32)
                        Text(L10n.t("replay.secondsShort"))
                            .font(.system(size: 11))
                            .foregroundStyle(EivizTheme.dim)
                        Button(L10n.t("replay.markLast")) { markLast() }
                            .frame(width: 94, height: 32)
                            .help(L10n.t("replay.markLastHint"))
                            .disabled(!isRecording)
                    }
                    Spacer(minLength: 0)
                    Button { showExport.toggle() } label: {
                        Label(L10n.t("replay.export"), systemImage: "square.and.arrow.up")
                    }
                    .frame(minWidth: 120, minHeight: 32)
                    .popover(isPresented: $showExport) {
                        exportBar
                    }
                }
            }
            HStack(alignment: .center, spacing: 8) {
                Text(health)
                    .font(.system(size: 11))
                    .foregroundStyle(Color(white: 0.54))
                    .lineLimit(1)
                    .truncationMode(.tail)
                Spacer()
                if !status.isEmpty {
                    Text(status)
                        .font(.system(size: 11))
                        .foregroundStyle(Color(white: 0.54))
                        .lineLimit(1)
                }
            }
            Text(L10n.t("replay.shortcutHelp"))
                .font(.system(size: 11))
                .foregroundStyle(Color(white: 0.42))
                .lineLimit(1)
        }
    }

    /// The tags of the selected clip, on the right of the transition row where the Windows
    /// deck keeps them.
    private var clipTagPanel: some View {
        HStack(spacing: 4) {
            Text(L10n.t("replay.tags"))
                .font(.system(size: 11))
                .foregroundStyle(Color(white: 0.54))
            if let uid = selectedClip, let clip = clips.first(where: { $0.uid == uid }),
               !clip.tags.isEmpty {
                ForEach(clip.tags, id: \.self) { tag in
                    Text(tag)
                        .font(.system(size: 11))
                        .padding(.horizontal, 6)
                        .padding(.vertical, 2)
                        .background(Color(white: 0.18))
                        .clipShape(Capsule())
                }
            } else {
                Text("—").font(.system(size: 11)).foregroundStyle(Color(white: 0.4))
            }
        }
    }

    /// A titled cluster of related deck controls. The label and the card are what
    /// separate "what this button does" (transport, marks, speed) from the rest of
    /// the bottom strip, which used to be one undifferentiated row of buttons.
    private func transportCluster<Content: View>(
        _ title: String,
        @ViewBuilder _ content: () -> Content
    ) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(title.uppercased())
                .font(.system(size: 9, weight: .semibold))
                .tracking(0.9)
                .foregroundStyle(EivizTheme.dim)
            HStack(spacing: 6) { content() }
                .padding(.horizontal, 10)
                .padding(.vertical, 6)
                .background(
                    RoundedRectangle(cornerRadius: 8).fill(EivizTheme.panel))
                .overlay(
                    RoundedRectangle(cornerRadius: 8)
                        .stroke(EivizTheme.stroke.opacity(0.65), lineWidth: 1))
        }
    }

    /// A speed preset. The current rate is filled, so the row reads as one choice
    /// instead of four identical buttons.
    private func speedButton(_ milli: Int32, _ title: String) -> some View {
        let selected = speedMilli == milli
        return Button(title) { setSpeed(milli) }
            .buttonStyle(.plain)
            .font(.system(size: 11, weight: selected ? .semibold : .regular))
            .foregroundStyle(selected ? Color.white : EivizTheme.text)
            .frame(width: 42, height: 26)
            .background(
                RoundedRectangle(cornerRadius: 4)
                    .fill(selected ? EivizTheme.toggleOn : EivizTheme.button))
            .overlay(
                RoundedRectangle(cornerRadius: 4)
                    .stroke(selected ? EivizTheme.toggleOn : EivizTheme.stroke, lineWidth: 1))
    }

    private func transportReadout(
        _ title: String,
        _ value: String,
        color: Color = EivizTheme.text
    ) -> some View {
        VStack(alignment: .leading, spacing: 1) {
            Text(title)
                .font(.system(size: 10))
                .foregroundStyle(Color(white: 0.54))
            Text(value)
                .font(.system(size: 16, design: .monospaced))
                .foregroundStyle(value.hasPrefix("--") ? EivizTheme.dim : color)
        }
    }

    private var remainingClipText: String {
        guard let left = ReplayDeckMath.remainingClip(
            position: displayPlayhead,
            channelOut: channelOutFrame,
            markOut: outFrame)
        else { return "--:--:--:--" }
        return ReplayTime.duration(displayPlayhead, displayPlayhead + left, fps)
    }

    private var remainPlaylistText: String {
        let frame = displayPlayhead
        let left = ReplayDeckMath.remainingPlaylist(clips: clips, position: frame)
        return left > 0 ? ReplayTime.duration(frame, frame + left, fps) : "--:--:--:--"
    }

    private var fps: (num: UInt32, den: UInt32) {
        guard let document else { return (60_000, 1_001) }
        return mixer.replayFps(document)
    }

    private var channels: [ReplayChannelInfo] { document?.channels ?? [] }
    private var channelInfo: ReplayChannelInfo? {
        channels.first(where: { $0.index == channel })
    }
    private var angles: [ReplayAngleInfo] { document?.angles ?? [] }
    /// The playlist the selected channel plays. A project can hold several, and the
    /// channel is what points at one.
    private var playlistId: UInt64 { document?.channelPlaylist(channelIndex: channel) ?? 0 }
    private var clips: [ReplayClipInfo] { document?.clips(playlistId: playlistId) ?? [] }
    private var playlists: [PlaylistInfo] { document?.playlists ?? [] }

    private var outputCaption: String {
        guard let item = channels.first(where: { $0.index == channel }) else {
            return L10n.t("replay.noChannels")
        }
        return L10n.format(
            "replay.outputLabel",
            item.label,
            L10n.t(transport.playing ? "replay.playing" : "replay.stopped")
        )
    }

    private var liveCaption: String {
        guard let angle = activeAngle else { return L10n.t("replay.noActiveAngle") }
        return L10n.format("replay.inputLabel", angle.label)
    }

    /// Source the selected channel paints into, which is what "output" means.
    private var channelSource: UInt64 {
        guard let item = channels.first(where: { $0.index == channel }) else { return 0 }
        return item.sourceId
    }

    private var activeAngle: ReplayAngleInfo? {
        let active = document?.activeAngleId ?? 0
        return angles.first { $0.id == active } ?? angles.first
    }

    private var stateText: String {
        // A Remote drives Replay on the machine that owns the recording, so there is
        // no recording here to measure. Reporting "idle" would be a lie.
        if mixer.isRemote { return L10n.t("replay.stateRemote") }
        let base: String
        if let stats, stats.state != 0 {
            switch stats.state {
            case 1: base = recordingText(stats)
            case 2: base = L10n.t("replay.stateStopped")
            default: base = L10n.t("replay.stateIdle")
            }
        } else {
            base = L10n.t("replay.stateIdle")
        }
        // The count was read once this tick; polling the disk inside a computed
        // property means a stat call per render.
        if missingRecordings > 0 {
            return base + "  " + L10n.format("replay.mediaMissing", "\(missingRecordings)")
        }
        return base
    }

    private var isRecording: Bool { stats?.state == 1 }

    /// Turns chase playback on or off. Only a scratch playback from the seek bar
    /// follows the recording; a playlist clip keeps its cut point. The mode is
    /// meaningless once the recorder stops.
    private func setChase(_ on: Bool) {
        let want = on && isRecording
        guard want != chasing else { return }
        if mixer.replayChase(channel: channel, on: want) {
            chasing = want
        }
    }

    /// Length of the mark, or a placeholder while it is incomplete.
    private var markDuration: String {
        guard let start = inFrame, let end = outFrame, end > start else { return "--:--:--:--" }
        return ReplayTime.duration(start, end, fps)
    }

    /// What the recorder is doing, in the operator's words. A disk that ran out of
    /// room says so; a store that has not measured free space yet reports zero,
    /// which must not read as "full".
    private func recordingText(_ snapshot: EivizReplayStats) -> String {
        if snapshot.issues & ReplayIssues.storageFull != 0 {
            return L10n.t("replay.stateRecordingNoSpace")
        }
        if snapshot.remaining_secs == UInt32.max {
            return L10n.t("replay.stateRecordingUnknown")
        }
        return L10n.format("replay.stateRecording", ReplayTime.clock(snapshot.remaining_secs))
    }

    /// Every angle at once, live from its own monitor. The selected angle keeps the
    /// same border the numbered strip uses, so clicking a tile still means "use this
    /// one for the next mark".
    private var angleMultiview: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 8) {
                Text(L10n.t("replay.angles")).fontWeight(.bold)
                Button(L10n.t("replay.multiview")) { multiview = false }
                    .controlSize(.small)
                    .tint(.green)
                Spacer()
            }
            LazyVGrid(
                columns: [GridItem(.adaptive(minimum: 190), spacing: 6)],
                spacing: 6
            ) {
                ForEach(angles) { angle in
                    let selected = (document?.activeAngleId ?? 0) == angle.id
                    Button {
                        selectAngle(angle.id)
                    } label: {
                        VStack(spacing: 2) {
                            if let monitor = angleMonitors[angle.id], monitor != 0 {
                                MetalPreviewRepresentable(
                                    role: .monitor(monitorId: monitor, sourceId: angle.liveSourceId),
                                    presentInterval: deckPresentInterval
                                )
                                .aspectRatio(16.0 / 9.0, contentMode: .fit)
                                .frame(maxWidth: .infinity)
                                .background(Color.black)
                                .allowsHitTesting(false)
                            } else {
                                Color.black.aspectRatio(16.0 / 9.0, contentMode: .fit)
                            }
                            Text(angle.label)
                                .font(.caption2)
                                .lineLimit(1)
                                .frame(maxWidth: .infinity, alignment: .leading)
                        }
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .contentShape(Rectangle())
                    .overlay(
                        RoundedRectangle(cornerRadius: 6)
                            .stroke(selected ? Color.green : Color.gray.opacity(0.4),
                                    lineWidth: selected ? 3 : 1)
                    )
                }
            }
        }
        .frame(width: 430, alignment: .leading)
    }

    /// Every event on one line, edited in that line: its name and its protection are
    /// cells, so nothing is "select one, then use the buttons above".
    private var eventList: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(L10n.t("replay.events")).fontWeight(.bold)
            ReplayEventTable(
                events: document?.events ?? [],
                fps: fps,
                selection: $selectedEvent,
                rename: { renameEvent($0, $1) },
                protect: { setEventProtected($0, $1) },
                setRange: { id, start, end in setEventRange(id, start, end) },
                addToPlaylist: { addEventToPlaylist($0) },
                remove: { deleteEvent($0) },
                parseIssue: { issue in
                    status = L10n.t(ReplayDeckMath.timecodeIssueKey(issue))
                })
            if (document?.events ?? []).isEmpty {
                Text(L10n.t("replay.noEvents"))
                    .font(.caption)
                    .foregroundStyle(EivizTheme.dim)
            }
        }
    }

    /// The playlist this channel plays, with every clip on one line and its settings
    /// edited in that line: angle, speed, transition, length, gain, pitch and audio are
    /// cells, so nothing is "select a clip, then use the controls below".
    private var playlist: some View {
        VStack(alignment: .leading, spacing: 4) {
            HStack(alignment: .center, spacing: 4) {
                Text(L10n.t("replay.playlist")).fontWeight(.bold)
                Picker("", selection: Binding(
                    get: { playlistId },
                    set: { selectPlaylist($0) }
                )) {
                    ForEach(playlists) { item in
                        Text(item.label).tag(item.id)
                    }
                }
                .labelsHidden()
                .frame(width: 160, height: 28)
                .help(L10n.t("replay.playlistPickHelp"))
                TextField("", text: Binding(
                    get: { playlists.first { $0.id == playlistId }?.name ?? "" },
                    set: { renamePlaylist(playlistId, $0) }
                ))
                .frame(width: 120, height: 28)
                .help(L10n.t("replay.playlistNameHelp"))
                Button(L10n.t("replay.playlistAdd")) { addPlaylist() }
                    .frame(minWidth: 40, minHeight: 28)
                    .help(L10n.t("replay.playlistAddHint"))
                Picker("", selection: $clipOrder) {
                    Text(L10n.t("replay.clipOrderAppend")).tag("Append")
                    Text(L10n.t("replay.clipOrderTimecode")).tag("Timecode")
                }
                .labelsHidden()
                .frame(width: 128, height: 28)
                .help(L10n.t("replay.clipOrderHint"))
                Button(L10n.t("replay.playlistRemove")) { deletePlaylist() }
                    .frame(minWidth: 40, minHeight: 28)
                    .disabled(playlists.count <= 1)
                    .help(L10n.t("replay.playlistRemove"))
                Spacer(minLength: 8)
            }
            HStack(alignment: .center, spacing: 4) {
                Spacer(minLength: 8)
                Button(L10n.t("replay.playlistPlay")) { playPlaylist() }
                    .frame(minWidth: 86, minHeight: 28)
                    .help(L10n.t("replay.playlistPlayHint"))
                Button(L10n.t("replay.pause")) { pausePlaylist() }
                    .frame(minWidth: 66, minHeight: 28)
                    .help(L10n.t("replay.pauseHint"))
                Button(L10n.t("replay.playlistStop")) { stopPlaylist() }
                    .frame(minWidth: 52, minHeight: 28)
                    .help(L10n.t("replay.playlistStopHint"))
                Toggle(L10n.t("replay.playlistLoop"), isOn: Binding(
                    get: { looping },
                    set: { next in
                        if mixer.replayLoop(channel: channel, on: next) {
                            looping = next
                        } else {
                            status = L10n.t("replay.commandRefused")
                        }
                    }))
                .toggleStyle(.button)
                .frame(minWidth: 60, minHeight: 28)
                Toggle(L10n.t("replay.playlistHold"), isOn: Binding(
                    get: { holdLast },
                    set: { next in
                        if mixer.replayHoldLast(channel: channel, on: next) {
                            holdLast = next
                        } else {
                            status = L10n.t("replay.commandRefused")
                        }
                    }))
                .toggleStyle(.button)
                .frame(minWidth: 72, minHeight: 28)
            }
            ReplayClipTableWindows(
                clips: clips,
                angles: angles,
                fps: fps,
                handlers: ReplayClipHandlers(
                    outText: { clipOutText($0) },
                    angle: { setClipAngle($0, $1) },
                    speed: { setClipSpeed($0, $1) },
                    transitionKind: { setClipTransition($0, kind: $1, timing: nil, frames: nil) },
                    transitionDirection: { setClipTransition($0, direction: $1) },
                    transitionTiming: { setClipTransition($0, kind: nil, timing: $1, frames: nil) },
                    transitionFrames: { setClipTransition($0, kind: nil, timing: nil, frames: $1) },
                    gain: { setClipGain($0, $1) },
                    preservePitch: { setClipPitch($0, $1) },
                    audio: { setClipAudioChoice($0, $1) },
                    tags: { setClipTagsText($0, $1) },
                    cue: { cue($0) },
                    remove: { removeClip($0) }),
                playingUid: playingClipUid,
                selection: $selectedClip)
        }
    }

    private var exportBar: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(L10n.t("replay.exportHint"))
                .font(.system(size: 11))
                .foregroundStyle(Color(white: 0.69))
                .fixedSize(horizontal: false, vertical: true)
            HStack(spacing: 8) {
                Text(L10n.t("replay.exportMode"))
                    .frame(width: 90, alignment: .leading)
                Picker("", selection: $exportMode) {
                    Text(L10n.t("replay.exportClip")).tag("Clip")
                    Text(L10n.t("replay.exportPlaylistTransitions")).tag("PlaylistWithTransitions")
                    Text(L10n.t("replay.exportPlaylistCut")).tag("Playlist")
                    Text(L10n.t("replay.exportAngle")).tag("Angle")
                    Text(L10n.t("replay.exportAllAngles")).tag("AllAngles")
                }
                .labelsHidden()
                .frame(width: 220, height: 32)
                Text(L10n.t("replay.exportCodec"))
                    .padding(.leading, 12)
                Picker("", selection: $exportCodec) {
                    Text("H.264").tag("H264")
                    Text("HEVC").tag("Hevc")
                }
                .labelsHidden()
                .frame(width: 120, height: 32)
                Spacer()
            }
            HStack(spacing: 8) {
                Text(L10n.t("replay.exportPath"))
                    .frame(width: 90, alignment: .leading)
                TextField("", text: $exportPath)
                    .frame(maxWidth: .infinity, minHeight: 32, maxHeight: 32)
                Button(L10n.t("replay.browse")) { chooseExportPath() }
                    .frame(minWidth: 90, minHeight: 32)
            }
            Text(exporter.status)
                .font(.system(size: 11))
                .foregroundStyle(Color(white: 0.69))
                .fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 0)
            HStack(spacing: 10) {
                Spacer()
                Button(L10n.t("replay.exportStart")) { startExport() }
                    .disabled(exporter.busy)
                    .frame(minWidth: 130, minHeight: 36)
                Button(L10n.t("replay.close")) {
                    if exporter.busy { cancelExport() }
                    showExport = false
                }
                .frame(minWidth: 110, minHeight: 36)
            }
        }
        .padding(16)
        .frame(width: 720, height: 360)
    }

    private func chooseExportPath() {
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.mpeg4Movie]
        panel.nameFieldStringValue = "replay-\(ReplayView.stamp()).mp4"
        if panel.runModal() == .OK, let url = panel.url {
            exportPath = url.path
        }
    }

    private static func stamp() -> String {
        let formatter = DateFormatter()
        formatter.dateFormat = "yyyyMMdd-HHmmss"
        return formatter.string(from: Date())
    }

    private func cancelExport() {
        exporter.cancel(mixer: mixer)
    }

    private func startExport() {
        guard let document else { return }
        let typedPath = exportPath.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !typedPath.isEmpty else {
            exporter.report(L10n.t("replay.exportNeedPath"))
            return
        }
        let path = ReplayExportPlan.outputPath(typedPath)
        if stats?.state == 1 {
            let alert = NSAlert()
            alert.messageText = L10n.t("replay.exportWhileRecording")
            alert.alertStyle = .warning
            alert.addButton(withTitle: L10n.t("replay.exportStart"))
            alert.addButton(withTitle: L10n.t("dialog.cancel"))
            if alert.runModal() != .alertFirstButtonReturn { return }
        }
        let segments = exportSegments(mode: exportMode, document: document)
        let exports = exportClips(mode: exportMode)
        guard !segments.isEmpty || !exports.isEmpty else {
            exporter.report(L10n.t("replay.exportNothing"))
            return
        }
        if exportMode == "AllAngles" {
            // One file per angle, so a multi-camera export stays usable.
            for angle in document.angles {
                let angleSegments = segmentsFor(angle, in: segments)
                // An angle with nothing recorded has no file to write. Queueing it asked
                // the mixer to export an empty segment list, which failed and stopped the
                // remaining (recorded) angles from being written.
                guard !angleSegments.isEmpty else { continue }
                let target = ReplayExportPlan.anglePath(path, angleId: angle.id)
                // A refusal is the mixer saying this file cannot be written at all, so the
                // rest of the angles would fail the same way: stop rather than queue them.
                guard exporter.start(
                    json: exportJson(
                        path: target, document: document, segments: angleSegments),
                    label: (target as NSString).lastPathComponent,
                    mixer: mixer)
                else { break }
            }
        } else {
            exporter.start(
                json: exportJson(path: path, document: document, segments: segments, clips: exports),
                label: (path as NSString).lastPathComponent,
                mixer: mixer)
        }
    }

    /// The playlist clips a mode exports, with the transition out of each one.
    ///
    /// A single clip has nothing to join to, so its transition is not exported: there is
    /// no next clip for it to dissolve into.
    private func exportClips(mode: String) -> [(clip: ReplayClipInfo, transition: ReplayTransitionInfo?)] {
        ReplayExportPlan.clips(mode: mode, clips: clips, selectedClip: selectedClip)
    }

    /// Export progress, and the queue that follows it. The runner owns both.
    private func refreshExport() {
        exporter.poll(mixer: mixer)
    }

    /// Segments the chosen mode writes, in order.
    /// Whole recordings a mode exports. The planning itself lives in `ReplayExportPlan`, so
    /// the window only supplies what it knows.
    private func exportSegments(mode: String, document: ReplayDocument) -> [(UInt32, UInt64, UInt64)] {
        ReplayExportPlan.segments(
            mode: mode,
            clips: clips,
            angles: document.angles,
            active: document.activeAngleId,
            range: { mixer.replayAngleRange($0) })
    }

    private func segmentsFor(
        _ angle: ReplayAngleInfo,
        in segments: [(UInt32, UInt64, UInt64)]
    ) -> [(UInt32, UInt64, UInt64)] {
        segments.filter { $0.0 == angle.id }
    }

    private func exportJson(
        path: String,
        document: ReplayDocument,
        segments: [(UInt32, UInt64, UInt64)],
        clips: [(clip: ReplayClipInfo, transition: ReplayTransitionInfo?)] = []
    ) -> String {
        let format = document.raw["format"]?.objectValue ?? [:]
        let width = format["width"]?.uint32Value ?? 1920
        let height = format["height"]?.uint32Value ?? 1080
        let fps = document.fps
        // Matches the recording profiles: HQ carries the most detail.
        let bitrate: UInt32 = switch document.profile {
        case "Hq": 40_000_000
        case "Lq": 8_000_000
        default: 20_000_000
        }
        let list = segments
            .map { "{\"angleId\":\($0.0),\"fromFrame\":\($0.1),\"toFrame\":\($0.2)}" }
            .joined(separator: ",")
        let clipList = clips.map { ReplayExportJson.clip($0.clip, $0.transition) }
            .joined(separator: ",")
        return """
        {"path":\(ReplayJson.string(path)),"width":\(width),"height":\(height),\
        "fpsNum":\(fps.num),"fpsDen":\(fps.den),"bitrate":\(bitrate),\
        "sampleRate":48000,"channels":2,"withAudio":true,"codec":"\(exportCodec)",\
        "segments":[\(list)],"clips":[\(clipList)]}
        """
    }

    private func load() {
        document = mixer.replayDocument
        loadedJson = document?.json ?? ""
        // A session saved before source switching cleared the unused id would keep failing
        // the core's "records an input, so it cannot name scene" check forever.
        if var current = document, current.normalizeAngleSources() {
            save(current)
        }
        if let first = channels.first {
            channel = first.index
        }
        // The transition editors start from the document, not from their field
        // defaults: without this the first change saved "Cut / 0 frames" over
        // whatever the playlist really asked for.
        loadDefaultTransition()
        if outputMonitor == 0 {
            outputMonitor = mixer.allocateMonitorId()
        }
        if liveMonitor == 0 {
            liveMonitor = mixer.allocateMonitorId()
        }
    }

    /// One monitor per angle, allocated while the surface budget still has room. The
    /// body only reads this, so no state changes during layout. An angle the budget
    /// cannot take stays without a monitor; its tile says "Limit reached" instead of
    /// turning into a black box nobody can explain.
    ///
    /// The places of output and live are counted first: their surfaces may not have
    /// attached yet when this runs, and the deck's own two pictures must not be pushed
    /// out by its numbered tiles.
    private func ensureAngleMonitors() {
        guard let document, !mixer.isRemote else { return }
        var monitors = angleMonitors.filter { id, _ in
            document.angles.contains { $0.id == id }
        }
        for angle in document.angles where (monitors[angle.id] ?? 0) == 0 {
            monitors[angle.id] = mixer.allocateMonitorId()
        }
        if monitors != angleMonitors {
            angleMonitors = monitors
        }
    }

    /// Where the frames went: what the readback delivered, what the encoder
    /// accepted, and what the disk is doing. Without it an operator only sees that
    /// a recording is short, not which stage lost the picture. Takes the snapshot the
    /// tick already read, so the health line does not ask the mixer again.
    private func refreshHealth(_ snapshot: (stats: EivizReplayStats, angles: [EivizReplayAngleStats])?) {
        // The recording runs somewhere else, so its health is read there.
        if mixer.isRemote {
            health = L10n.t("replay.remoteMonitor")
            return
        }
        // Kept while a recording exists, including after it stopped, so the reason
        // it stopped stays readable.
        guard let snapshot, snapshot.stats.state != 0 else {
            health = ""
            return
        }
        let wanted = ReplayHealth.watchedAngle(
            active: document?.activeAngleId ?? 0,
            angles: document?.angles ?? [])
        let angle = snapshot.angles.first(where: { $0.angle_id == wanted })
        health = ReplayHealth.line(stats: snapshot.stats, angle: angle)
    }

    private func refresh() {
        // One read feeds the state line, the transport and the health line: the old
        // tick asked for a plain copy and then the full per-angle copy of the same
        // numbers half a line later.
        let snapshot = mixer.replayStatsWithAngles()
        stats = snapshot?.stats
        refreshHealth(snapshot)
        // What rows and the state line read this tick, copied once. A replay deck
        // with dozens of clips used to pay a mixer call per OUT cell and a disk stat
        // per recording every time the table drew.
        ensureAngleMonitors()
        recordingUuid = mixer.isRemote ? "" : MixerFFI.replayRecordingUuid()
        var ranges: [UInt32: (first: UInt64, last: UInt64)] = [:]
        for angle in angles {
            ranges[angle.id] = mixer.replayAngleRange(angle.id)
        }
        angleRanges = ranges
        missingRecordings = document?.missingRecordingCount(
            skip: (stats?.state == 1 && !recordingUuid.isEmpty) ? recordingUuid : nil) ?? 0
        // The core can change the document (remote edits, the vMix API), so adopt
        // anything we did not write ourselves. The compare is structural: re-encoding
        // the host copy normalized it into a constant mismatch.
        if let latest = mixer.replayDocument, latest.json != loadedJson {
            document = latest
            loadedJson = latest.json
            // A newly added angle needs its own monitor now; waiting for the next
            // tick left the multiview tile black until the deck was reopened.
            ensureAngleMonitors()
            loadDefaultTransition()
        }
        if channels.isEmpty {
            load()
        } else {
            let shown = ReplayDeckMath.channelToShow(channels: channels, current: channel)
            if shown != channel {
                channel = shown
            }
        }
        // A selection that names something the document no longer has is not a selection.
        if let uid = selectedClip, !clips.contains(where: { $0.uid == uid }) {
            selectedClip = nil
        }
        if let id = selectedEvent,
           !(document?.events.contains(where: { $0.id == id }) ?? false) {
            selectedEvent = nil
        }
        // The mixer owns the transport, so the deck reads the play state back instead of
        // trusting the button it last pressed. A Remote cannot read it and keeps its own.
        //
        // A channel the deck has just started is left alone for a moment: the mixer takes a
        // frame or two to report the change, and reading it too soon put the button back to
        // "Play" over a feed that was already running, so the next press paused it.
        //
        // Only the play state waits. The position is not a transport answer: freezing it
        // for the grace period made the bar and its timecode sit still after every Play,
        // then jump to where the picture already was, and the same during a clip.
        if !mixer.isRemote,
           let state = MixerFFI.replayChannels().first(where: { $0.channel_index == channel }) {
            if let settleUntil, Date() < settleUntil {
                // Inside the grace period after Live or Play: the deck's own answer stands.
            } else {
                settleUntil = nil
                transport = ReplayTransportRules.adopt(transport, mixerPlaying: state.playing != 0)
            }
            if state.speed_milli > 0 {
                speedMilli = state.speed_milli
            }
            playingClipUid = clips.first {
                ReplayDeckMath.clipUidHash($0.uid) == state.clip_uid_hash
            }?.uid
            channelOutFrame = state.out_frame
            syncPlayhead(reported: state.position_frame)
            // Opening the deck on a channel parked at the live edge starts at the
            // beginning of the recording. A channel that is already playing, or that an
            // operator left holding a frame in the middle, is left where it is.
            if !didInitialSeek {
                didInitialSeek = true
                let atEdge = state.position_frame &+ 4 >= recordingHead
                if state.playing == 0, atEdge {
                    parkAtRecordingStart()
                }
            }
        }
        // Chase only means something while the recorder is writing. When it stops,
        // the scratch clip is left at the last written frame like any other clip.
        if !isRecording, chasing {
            setChase(false)
        }
        refreshExport()
        // The peaks live with the recording, so a Remote has no waveform to draw.
        if !mixer.isRemote, let document, let angleId = watchAngle(document) {
            let peaks = MixerFFI.replayPeaks(
                recordingUuid: waveformRecordingUuid,
                angleId: angleId)
            if peaks.mins.count != peakMins.count {
                peakMins = peaks.mins
                peakMaxes = peaks.maxes
            } else if !peaks.mins.isEmpty {
                peakMins = peaks.mins
                peakMaxes = peaks.maxes
            }
            peakDropped = peaks.dropped
        }
    }

    /// Angle whose waveform is on screen: the one the operator selected, else the
    /// first.
    private func watchAngle(_ document: ReplayDocument) -> UInt32? {
        let active = document.activeAngleId
        if active != 0 {
            return active
        }
        return document.angles.first?.id
    }

    /// Recording whose waveform the deck should show: the selected clip/event,
    /// then the clip on air, then the newest recording.
    private var waveformRecordingUuid: String {
        if let uid = selectedClip, let clip = clips.first(where: { $0.uid == uid }) {
            return clip.recordingUuid
        }
        if let uid = playingClipUid, let clip = clips.first(where: { $0.uid == uid }) {
            return clip.recordingUuid
        }
        if let id = selectedEvent,
           let event = document?.events.first(where: { $0.id == id }) {
            return event.recordingUuid
        }
        return document?.latestRecordingUuid ?? ""
    }

    /// Waveform strip. Each column is the min/max of the buckets it covers, which
    /// is how a quiet gap to cut on becomes visible. The marks and the record head
    /// are drawn on it so the operator can see where the cut lands.
    /// Frames shown by the waveform. The playhead is the centre, so the strip
    /// scrolls under a fixed cursor while playback runs. "All" is the only mode
    /// that cannot centre the playhead: it shows the retained recording.
    private var waveformFrameWindow: (start: Double, end: Double) {
        guard let document else { return (0, 1) }
        let fps = max(1.0, ReplayTime.rate(document.fps))
        let head = Double(displayPlayhead)
        if waveformSeconds > 0 {
            let width = waveformSeconds * fps
            let start = head - width / 2
            return (start, start + width)
        }
        return (seekRange.lowerBound, max(seekRange.lowerBound + 1, seekRange.upperBound))
    }

    private var waveform: some View {
        Canvas { context, size in
            let buckets = peakMins.count
            guard buckets > 0, size.width > 1, peakMaxes.count == buckets,
                  let document else { return }
            let (windowStart, windowEnd) = waveformFrameWindow
            let windowFrames = max(1, windowEnd - windowStart)
            let rate = Double(MixerFFI.replayPeakRate())
            let framesPerSecond = max(1.0, ReplayTime.rate(document.fps))
            guard rate > 0 else { return }
            let firstBucket = Int(peakDropped)
            let columns = Int(size.width)
            let middle = size.height / 2
            let scale = middle - 2
            for column in 0..<columns {
                let fromFrame = windowStart + windowFrames * Double(column) / Double(columns)
                let toFrame = windowStart + windowFrames * Double(column + 1) / Double(columns)
                let from = max(firstBucket, Int(fromFrame * rate / framesPerSecond))
                let to = min(firstBucket + buckets, Int(toFrame * rate / framesPerSecond))
                guard to > from else { continue }
                var low = Float.greatestFiniteMagnitude
                var high = -Float.greatestFiniteMagnitude
                for bucket in from..<to {
                    let index = bucket - firstBucket
                    low = min(low, peakMins[index])
                    high = max(high, peakMaxes[index])
                }
                guard low <= high else { continue }
                var path = Path()
                path.move(to: CGPoint(x: Double(column) + 0.5, y: middle - Double(high) * scale))
                path.addLine(to: CGPoint(x: Double(column) + 0.5, y: middle - Double(low) * scale))
                context.stroke(path, with: .color(.green), lineWidth: 1)
            }
            // Absolute bucket numbering, so a frame maps to the same column here as
            // it does in the mixer's own bucket list.
            let marks: [(UInt64?, Color, CGFloat)] = [
                (inFrame, .yellow, 1),
                (outFrame, .yellow, 1),
                (displayPlayhead, .red, 2),
            ]
            for (frame, color, width) in marks {
                guard let frame, frame != 0 else { continue }
                let x = CGFloat((Double(frame) - windowStart) / windowFrames) * size.width
                guard x >= 0, x <= size.width else { continue }
                var path = Path()
                path.move(to: CGPoint(x: x, y: 0))
                path.addLine(to: CGPoint(x: x, y: size.height))
                context.stroke(path, with: .color(color), lineWidth: width)
            }
        }
        .frame(height: 48)
        .background(Color.black.opacity(0.35))
        // Clicking the waveform moves the playhead; Shift-click sets Mark In there and
        // Control-click sets Mark Out. The waveform is where the quiet moment is visible,
        // so a cut is struck where the operator is looking instead of seeking, looking
        // away to the buttons, and pressing one while the playhead runs on. The
        // modifiers are read when the gesture starts: SwiftUI's drag events do not
        // carry them, and the class-level flag answers what the keyboard holds at
        // drag end, not what it held at click.
        .overlay(
            GeometryReader { proxy in
                Color.clear
                    .contentShape(Rectangle())
                    .gesture(
                        DragGesture(minimumDistance: 0)
                            .onChanged { drag in
                                // Plain drags scrub live. Shift/Control drags are
                                // choosing a mark, so they only commit on release.
                                let modifiers = NSEvent.modifierFlags
                                guard !modifiers.contains(.shift),
                                      !modifiers.contains(.control)
                                else { return }
                                if waveformDragStart == nil {
                                    waveformDragStart = playheadFrame
                                    let (start, end) = waveformFrameWindow
                                    waveformDragWindow = max(1, end - start)
                                }
                                guard Date().timeIntervalSince(lastWaveformSeek) >= 0.1,
                                      let origin = waveformDragStart
                                else { return }
                                lastWaveformSeek = Date()
                                // A swipe moves the picture by the distance dragged.
                                // Right means earlier, left means later, like a film
                                // strip pulled under the cursor.
                                let moved = -Double(drag.translation.width) / Double(proxy.size.width)
                                    * waveformDragWindow
                                let target = max(0, Double(origin) + moved)
                                seekFromWaveform(
                                    to: UInt64(target),
                                    keepPlaying: transport.playing)
                            }
                            .onEnded { drag in
                                if abs(drag.translation.width) < 3
                                    || NSEvent.modifierFlags.contains(.shift)
                                    || NSEvent.modifierFlags.contains(.control)
                                {
                                    seekOrMark(
                                        at: drag.location,
                                        size: proxy.size,
                                        modifiers: NSEvent.modifierFlags)
                                }
                                waveformDragStart = nil
                            }
                    )
            }
        )
    }

    /// What a click on the waveform does.
    private enum WaveformMark {
        case `in`
        case out
    }

    /// Maps a point on the waveform to a recording frame, then acts on it.
    ///
    /// The waveform draws only the buckets the store still holds, and the store may have
    /// dropped some from the front, so column zero is not frame zero: the dropped count
    /// is the offset, exactly as the drawing uses.
    private func waveformFrame(at point: CGPoint, size: CGSize) -> UInt64? {
        guard size.width > 1, let document else { return nil }
        let (start, end) = waveformFrameWindow
        let width = max(1, end - start)
        let ratio = min(max(Double(point.x / size.width), 0), 1)
        let frame = start + width * ratio
        guard frame.isFinite else { return nil }
        let fps = max(1.0, ReplayTime.rate(document.fps))
        let range = Double(seekRange.lowerBound)...Double(seekRange.upperBound)
        return UInt64(min(max(frame, range.lowerBound), range.upperBound))
    }

    private func seekOrMark(at point: CGPoint, size: CGSize, modifiers: NSEvent.ModifierFlags) {
        guard size.width > 1 else { return }
        guard let frame = waveformFrame(at: point, size: size) else { return }
        let mark: WaveformMark? =
            modifiers.contains(.shift) ? .in : (modifiers.contains(.control) ? .out : nil)
        switch mark {
        case .in:
            inFrame = frame
            outFrame = nil
            markOpen = true
            seekFromWaveform(to: frame)
        case .out:
            guard markOpen, let inFrame, frame > inFrame else {
                status = L10n.t("replay.markOutBeforeIn")
                return
            }
            // The range is the one the operator selected, so the event is written from it
            // here rather than from the mixer's own live mark.
            outFrame = frame
            markOpen = false
            createEvent(inFrame: inFrame, outFrame: frame)
        case nil:
            seekFromWaveform(to: frame)
        }
    }

    /// Seeks the playhead without changing whether the channel is playing.
    ///
    /// Dragging the waveform or taking a mark moves the picture off the live edge, so the
    /// strip draws proxies from here on. It does not start or stop anything, though: an
    /// operator who was paused stays paused, and one who was playing keeps playing from the
    /// new frame. The transport was handed that play state, and the deck keeps it.
    /// Moves the whole-recording slider. The bar spans the recording, so the seek must
    /// be able to leave the clip that is on air; otherwise the core clamps the target
    /// to that clip's IN/OUT and the thumb snaps back. A drag keeps the channel's play
    /// state: paused stays paused, playing keeps playing from the new frame.
    private func seekWhole(to frame: UInt64, keepPlaying: Bool = false) {
        cueScratchForSeek(target: frame, force: true)
        let accepted = mixer.replayTransport(
            channel: channel,
            playing: keepPlaying,
            speedMilli: speedMilli,
            seekFrame: Int64(frame)
        )
        if accepted {
            transport = keepPlaying
                ? ReplayTransportState(live: false, playing: true)
                : .held
            playheadFrame = frame
            setChase(keepPlaying)
            settleUntil = Date().addingTimeInterval(0.4)
        } else {
            let detail = MixerFFI.lastErrorText()
            status = detail.isEmpty ? L10n.t("replay.seekRefused") : detail
            scrubFrame = nil
            scrubSince = nil
        }
    }

    /// The whole-recording bar at frame zero: the first frame the store still holds.
    private func parkAtRecordingStart() {
        guard let angle = activeAngle,
              let range = mixer.replayAngleRange(angle.id),
              range.last > range.first
        else { return }
        scrubFrame = nil
        seekWhole(to: range.first)
    }

    /// Cues a scratch clip over the whole recording so a seek can land anywhere.
    ///
    /// `force` is for the whole-recording bar: it replaces the clip on air, because the
    /// operator asked for a frame outside it. The waveform and step paths keep the
    /// current clip (they are looking close to where the operator already is).
    ///
    /// A Remote cannot take the scratch cue: its protocol only cues clips its own
    /// document already holds, and "seek-scrub" is not one of them — the cue failed
    /// there and the seek with it. A live remote channel also ignores the plain seek
    /// (the rate the engine keeps for the recording edge wins), so the deck says why
    /// the drag did not move instead of letting the row go dead.
    private func cueScratchForSeek(target: UInt64, force: Bool = false) {
        if !force, !transport.live, playingClipUid != nil { return }
        if mixer.isRemote {
            status = L10n.t("replay.remoteSeekLive")
            return
        }
        guard let angle = activeAngle,
              let range = mixer.replayAngleRange(angle.id),
              range.last > range.first
        else { return }
        // During recording the store and the range belong to the recording being
        // written, not to the newest recording in the saved document. Naming the
        // document's older recording made the cue fail and left the channel live.
        let liveRecording = mixer.replayRecordingUuid()
        let recorded = document?.raw["recordings"]?.arrayValue?.last?
            .objectValue?["uuid"]?.stringValue ?? ""
        let recording = isRecording && !liveRecording.isEmpty
            ? liveRecording
            : (recorded.isEmpty ? liveRecording : recorded)
        guard !recording.isEmpty else { return }
        let clip = ReplayClipInfo(
            uid: "seek-scrub",
            angleId: angle.id,
            recordingUuid: recording,
            inFrame: range.first,
            outFrame: max(range.last, target),
            speed: 1,
            gainDb: 0,
            transition: .cut,
            tags: [],
            preservePitch: false,
            audioKind: "FollowAngle",
            audioAngleId: angle.id
        )
        if mixer.replayCue(channel: channel, clip: clip) {
            transport = .held
            playingClipUid = nil
        }
    }

    /// Writes the document back after an edit.
    ///
    /// A deletion is a decision, not an absence: the core cannot tell "the deck dropped this
    /// event" from "the deck never had it", so the caller says which ids it removed. Without
    /// that, saving after a deletion either resurrected the event or deleted one marked by
    /// somebody else in the meantime.
    private func save(
        _ updated: ReplayDocument,
        deletedEvents: [UInt64] = [],
        deletedClips: [String] = []
    ) {
        document = updated
        loadedJson = updated.json
        if !mixer.applyReplayDeck(
            updated,
            deletedEvents: deletedEvents,
            deletedClips: deletedClips)
        {
            // The core refused the edit, so it is not on air. Read back what it kept rather
            // than leaving the window showing something the mixer never took.
            status = L10n.t("replay.commandRefused")
            document = mixer.replayDocument
            loadedJson = document?.json ?? ""
        }
    }

    private func selectAngle(_ id: UInt32) {
        guard var current = document, current.activeAngleId != id else { return }
        current.setActiveAngle(id)
        save(current)
    }

    /// Marks the last N seconds as one event without walking the playhead: the range is
    /// written straight into the session, the same range Mark In / Mark Out would leave.
    /// The span is validated before it is converted: a NaN or a span past a day would
    /// have converted into an integer here and taken the deck down with the trap.
    private func markLast() {
        guard isRecording else {
            status = L10n.t("replay.markLastNeedsRecording")
            return
        }
        guard let snapshot = stats, var current = document else {
            status = L10n.t("replay.markOutFailed")
            return
        }
        guard let span = ReplayDeckMath.markLastSpan(secondsText: markLastSeconds, fps: fps) else {
            status = L10n.t("replay.markLastRange")
            return
        }
        let now = max(snapshot.recording_frame, snapshot.last_frame)
        let start = now > span ? now - span : 0
        let recording = mixer.replayRecordingUuid()
        guard !recording.isEmpty else {
            status = L10n.t("replay.markOutFailed")
            return
        }
        let name = L10n.format("replay.eventName", "\(current.events.count + 1)")
        let id = current.appendEvent(
            uuid: recording,
            inFrame: start,
            outFrame: now,
            name: name)
        // The session validates an event against its recording's range, and the range of a
        // recording still being written is the frame the recorder is on.
        current.setRecordingRange(uuid: recording, first: 0, last: now)
        addEventClipIfNeeded(id, to: &current)
        inFrame = start
        outFrame = now
        save(current)
    }

    /// Windows creates the event row at Mark In, with an open end, so the operator
    /// can see the highlight while the action is still running. Mark Out fills this
    /// row in rather than adding a second event.
    private func createOpenEvent(at frame: UInt64) {
        guard var current = document, current.autoAddToPlaylist else { return }
        let uuid = mixer.replayRecordingUuid()
        guard !uuid.isEmpty else { return }
        let name = L10n.format("replay.eventName", "\(current.events.count + 1)")
        openEventId = current.appendEvent(
            uuid: uuid,
            inFrame: frame,
            outFrame: 0,
            name: name
        )
        save(current)
    }

    private func markIn() {
        // A failed mark leaves the old one alone instead of showing a nonsense
        // timecode.
        if let mark = mixer.replayMarkIn() {
            inFrame = mark
            // A new Mark In starts a new range: the old Mark Out no longer applies.
            outFrame = nil
            markOpen = true
            createOpenEvent(at: mark)
            return
        }
        // A remote core keeps the mark, so this host only knows that one is open.
        // The frames come back with the session document, not from the mark.
        if mixer.isRemote {
            inFrame = nil
            outFrame = nil
            markOpen = true
            return
        }
        // Local mode returns the frame it marked, so nothing came back and there is
        // no recorded timeline yet: say so instead of opening a range that cannot be
        // closed.
        status = L10n.t("replay.markInFailed")
    }

    private func cancelMark() {
        inFrame = nil
        outFrame = nil
        markOpen = false
        openEventId = nil
    }

    private func markOut() {
        guard var current = document, markOpen else { return }
        let name = L10n.format("replay.eventName", "\(current.events.count + 1)")
        switch mixer.replayMarkOut(name: name) {
        case .refused:
            // The mark was refused, so the range is left open for another try.
            status = L10n.t("replay.markOutFailed")
        case .remote:
            // The core took the mark and created the event; this host never sees
            // the frames, and the event arrives with the session document.
            inFrame = nil
            outFrame = nil
            markOpen = false
            openEventId = nil
        case let .local(uuid, start, end):
            // Keep the range on screen after it is taken: the operator has to see
            // what was just cut, and the waveform and step buttons use the range.
            inFrame = start
            outFrame = end
            markOpen = false
            let id: UInt64
            if let open = openEventId,
               current.events.contains(where: { $0.id == open })
            {
                current.setEventRange(open, inFrame: start, outFrame: end)
                id = open
            } else {
                id = current.appendEvent(
                    uuid: uuid,
                    inFrame: start,
                    outFrame: end,
                    name: name
                )
            }
            openEventId = nil
            addEventClipIfNeeded(id, to: &current)
            save(current)
        }
    }

    /// Files an event for a range the operator chose on the waveform.
    ///
    /// The Mark Out button takes the mixer's own live edge. A range picked on the
    /// waveform is already on the recording, so it is written here instead of asking the
    /// core for a mark it would place somewhere else.
    private func createEvent(inFrame start: UInt64, outFrame end: UInt64) {
        guard var current = document else { return }
        let name = L10n.format("replay.eventName", "\(current.events.count + 1)")
        // The range belongs to the recording that is open. A Remote cannot read it, and
        // a range with no recording behind it cannot be played, so it is refused rather
        // than filed against nothing.
        let uuid = mixer.replayRecordingUuid()
        guard !uuid.isEmpty else {
            status = L10n.t("replay.markOutFailed")
            return
        }
        let id = current.appendEvent(uuid: uuid, inFrame: start, outFrame: end, name: name)
        addEventClipIfNeeded(id, to: &current)
        save(current)
    }

    // MARK: - Row edits
    //
    // Each list edits the row it belongs to, so these take the id of the item rather
    // than reading a selection. Nothing here is "select first, then change".

    private func renameEvent(_ id: UInt64, _ name: String) {
        guard var current = document else { return }
        current.renameEvent(id, name: name)
        save(current)
    }

    private func setEventRange(_ id: UInt64, _ inFrame: UInt64, _ outFrame: UInt64) {
        guard ReplayDeckMath.eventRangeValid(inFrame: inFrame, outFrame: outFrame) else {
            status = L10n.t("replay.markOutBeforeIn")
            return
        }
        guard var current = document else { return }
        current.setEventRange(id, inFrame: inFrame, outFrame: outFrame)
        save(current)
    }

    private func setEventProtected(_ id: UInt64, _ value: Bool) {
        guard var current = document else { return }
        current.setEventProtected(id, value)
        save(current)
    }

    private func deleteEvent(_ id: UInt64) {
        guard var current = document else { return }
        guard current.removeEventIfUnprotected(id) else {
            status = L10n.t("replay.eventProtected")
            return
        }
        // A clip keeps its own recording, range and angle, so it survives the event it
        // came from; only the reference to an event that is gone goes away.
        save(current, deletedEvents: [id])
    }

    private func removeClip(_ uid: String) {
        guard var current = document else { return }
        current.removeClip(playlistId: playlistId, uid: uid)
        if selectedClip == uid { selectedClip = nil }
        // An animation step that cued this clip has nothing left to fire.
        mixer.clearReplayCues(clipUid: uid)
        save(current, deletedClips: [uid])
    }

    private func setClipAngle(_ uid: String, _ angleId: UInt32) {
        guard var current = document else { return }
        current.setClipAngle(playlistId: playlistId, uid: uid, angleId: angleId)
        save(current)
    }

    private func setClipSpeed(_ uid: String, _ milli: Int32) {
        guard var current = document else { return }
        current.setClipSpeed(playlistId: playlistId, uid: uid, milli: milli)
        save(current)
    }

    /// Writes one part of a clip's transition, keeping the parts the caller left out.
    /// A cut has no length, so choosing it clears the frames instead of leaving a stale
    /// duration behind.
    private func setClipTransition(
        _ uid: String,
        kind: String? = nil,
        direction: String? = nil,
        timing: String? = nil,
        frames: UInt32? = nil
    ) {
        guard var current = document,
              let clip = clips.first(where: { $0.uid == uid })
        else { return }
        let nextKind = kind ?? clip.transition.kind
        let nextTiming = timing ?? clip.transition.timing
        var nextFrames = frames ?? clip.transition.durationFrames
        if nextKind == "Cut" {
            nextFrames = 0
        }
        nextFrames = min(nextFrames, 600)
        current.setClipTransition(
            playlistId: playlistId,
            uid: uid,
            transition: ReplayTransitionInfo(
                kind: nextKind,
                direction: direction ?? clip.transition.direction,
                timing: nextTiming,
                durationFrames: nextFrames
            )
        )
        save(current)
    }

    /// Writes the clip gain. The mixer clamps it, so a nonsense value is refused
    /// here rather than silently corrected.
    private func setClipGain(_ uid: String, _ db: Double) {
        guard var current = document else { return }
        guard db.isFinite, db >= -60.0, db <= 12.0 else {
            status = L10n.t("replay.gainRange")
            return
        }
        current.setClipGain(playlistId: playlistId, uid: uid, db: db)
        save(current)
    }

    /// Writes the pitch flag of the selected clip. Slow motion otherwise drops the
    /// pitch along with the speed.
    private func setClipPitch(_ uid: String, _ value: Bool) {
        guard var current = document else { return }
        current.setClipPreservePitch(playlistId: playlistId, uid: uid, value: value)
        save(current)
    }

    /// Writes the clip's audio source. A clip may deliberately be silent, or take
    /// another angle's sound.
    private func setClipAudioChoice(_ uid: String, _ value: String) {
        guard var current = document else { return }
        if value.hasPrefix("Angle:") {
            let id = UInt32(value.dropFirst("Angle:".count)) ?? 0
            current.setClipAudio(playlistId: playlistId, uid: uid, kind: "Angle", angleId: id)
        } else {
            current.setClipAudio(playlistId: playlistId, uid: uid, kind: value, angleId: 0)
        }
        save(current)
    }

    /// Writes a clip's tags from the comma separated text in its row.
    private func setClipTagsText(_ uid: String, _ text: String) {
        guard var current = document else { return }
        var tags: [String] = []
        for raw in text.split(separator: ",") {
            let tag = raw.trimmingCharacters(in: .whitespacesAndNewlines)
            if tag.isEmpty || tags.contains(tag) {
                continue
            }
            tags.append(tag)
        }
        current.setClipTags(playlistId: playlistId, uid: uid, tags: tags)
        save(current)
    }

    // MARK: - Playlist edits

    /// Points the channel at another playlist: that is what "which playlist" means.
    private func setDecodeBackend(_ backend: String) {
        guard var current = document else { return }
        current.setChannelDecodeBackend(channelIndex: channel, backend: backend)
        save(current)
    }

    private func selectPlaylist(_ id: UInt64) {
        guard var current = document, id != 0 else { return }
        current.setChannelPlaylist(channelIndex: channel, playlistId: id)
        save(current)
    }

    private func renamePlaylist(_ id: UInt64, _ name: String) {
        guard var current = document else { return }
        guard current.renamePlaylist(id, name: name) else {
            return
        }
        save(current)
    }

    /// Adds a playlist and points this channel at it: creating one and then having to
    /// select it would be two steps for one intention.
    private func addPlaylist() {
        guard var current = document else { return }
        let id = current.addPlaylist(name: L10n.format("replay.playlistDefaultName", "\(playlists.count + 1)"))
        current.setChannelPlaylist(channelIndex: channel, playlistId: id)
        save(current)
    }

    private func deletePlaylist() {
        guard var current = document, playlists.count > 1 else {
            status = L10n.t("replay.playlistLast")
            return
        }
        let users = current.channelsUsingPlaylist(playlistId)
        if users > 1 {
            status = L10n.format("replay.playlistInUse", "\(users)")
            return
        }
        let clips = current.clips(playlistId: playlistId).count
        if clips > 0 {
            let alert = NSAlert()
            alert.messageText = L10n.format("replay.playlistDeleteClips", "\(clips)")
            alert.alertStyle = .warning
            alert.addButton(withTitle: L10n.t("replay.playlistRemove"))
            alert.addButton(withTitle: L10n.t("dialog.cancel"))
            guard alert.runModal() == .alertFirstButtonReturn else { return }
        }
        let removed = playlistId
        _ = current.removePlaylist(removed)
        if let next = current.playlists.first {
            // Any channel that named the deleted playlist has to follow it to the one
            // this deck now shows; the core does not repair a dangling reference.
            current.repointChannels(from: removed, to: next.id)
            current.setChannelPlaylist(channelIndex: channel, playlistId: next.id)
        }
        save(current)
    }

    private func deleteEvent() {
        guard var current = document, let id = selectedEvent else {
            status = L10n.t("replay.needEvent")
            return
        }
        guard current.removeEventIfUnprotected(id) else {
            status = L10n.t("replay.eventProtected")
            return
        }
        // A clip keeps its own recording, range and angle, so it survives the event
        // it came from; only the reference to an event that is gone goes away.
        save(current, deletedEvents: [id])
        selectedEvent = nil
    }

    /// Every event path shares the auto-add rule, including the clip-order setting.
    private func addEventClipIfNeeded(_ eventId: UInt64, to current: inout ReplayDocument) {
        guard current.autoAddToPlaylist else { return }
        let angleId = current.activeAngle
        guard angleId != 0 else {
            status = L10n.t("replay.needAngle")
            return
        }
        _ = current.addEventClip(
            eventId: eventId,
            angleId: angleId,
            playlistId: current.channelPlaylist(channelIndex: channel),
            sortByTimecode: clipOrder == "Timecode")
    }

    private func addEventToPlaylist(_ event: ReplayEventInfo) {
        guard var current = document else { return }
        let angleId = current.activeAngle
        guard angleId != 0 else {
            status = L10n.t("replay.needAngle")
            return
        }
        // Add to the playlist the channel is on, not merely the first one.
        let target = current.ensurePlaylist(preferred: playlistId)
        _ = current.appendClip(playlistId: target, event: event, angleId: angleId)
        if clipOrder == "Timecode" {
            current.sortClips(playlistId: target)
        }
        save(current)
    }

    /// Cue the selected clip, or the newest clip when none is selected, and hold on
    /// its first frame. The operator's next action is Play, not Cue + seek + Pause.
    private func cueReady() {
        let clip = selectedClip.flatMap { uid in clips.first { $0.uid == uid } }
            ?? clips.last
        guard let clip else {
            status = L10n.t("replay.noClips")
            return
        }
        cue(clip)
    }

    private func cue(_ clip: ReplayClipInfo) {
        if mixer.replayCue(channel: channel, clip: clip) {
            // Cue once and stop on the first frame: the next Play starts the clip
            // without another seek. This is the operator's "ready to play" state.
            transport = .held
            playingClipUid = clip.uid
            setChase(false)
            channelOutFrame = clip.outFrame
            // The mixer reports the same frame on the next tick; setting it here makes
            // the bar follow the click even before that tick arrives.
            scrubFrame = nil
            scrubSince = nil
            playheadFrame = clip.inFrame
            settleUntil = Date().addingTimeInterval(1.0)
            status = L10n.t("replay.cued")
        } else {
            let detail = MixerFFI.lastErrorText()
            status = detail.isEmpty ? L10n.t("replay.cueRefused") : detail
        }
    }

    /// Clicking an event previews its range as a one-off clip: Play starts the event,
    /// and the bar lands on its first frame now.
    private func previewEvent(_ event: ReplayEventInfo) {
        guard let angle = activeAngle else { return }
        let clip = ReplayClipInfo(
            uid: "event-preview-\(event.id)",
            angleId: angle.id,
            recordingUuid: event.recordingUuid,
            inFrame: event.inFrame,
            outFrame: event.outFrame,
            speed: 1,
            gainDb: 0,
            transition: .cut,
            tags: [],
            preservePitch: false,
            audioKind: "FollowAngle",
            audioAngleId: angle.id
        )
        cue(clip)
    }

    /// Writes the playlist default. New clips start on it, so an operator who
    /// sets "always dissolve" does not edit every clip by hand.
    private func applyDefaultTransition() {
        guard var current = document else { return }
        let frames = defaultKind == "Cut" ? 0 : UInt32(defaultFrames) ?? 0
        // Loading the document writes the same values back into the editors, which
        // fires onChange. Saving the identical transition is only an echo, and a
        // half-loaded editor would clobber the real frames with zero. Direction
        // has no editor here, so it stays whatever the document already has.
        let existing = current.defaultTransition(playlistId: playlistId)
        let next = ReplayTransitionInfo(
            kind: defaultKind,
            direction: existing.direction,
            timing: defaultTiming,
            durationFrames: frames
        )
        if existing == next {
            return
        }
        current.setDefaultTransition(playlistId: playlistId, transition: next)
        save(current)
    }

    /// Shows the playlist default in the editors.
    private func loadDefaultTransition() {
        guard let current = document else { return }
        let fallback = current.defaultTransition(playlistId: playlistId)
        defaultKind = fallback.kind
        defaultTiming = fallback.timing
        defaultFrames = "\(fallback.durationFrames)"
    }

    private func record(_ on: Bool) {
        // A recorder without storage or angles writes nothing, so the reason is
        // named here instead of leaving the mixer's bare refusal on screen.
        if on, let current = document,
           current.storages.isEmpty || current.angles.isEmpty {
            status = L10n.t("replay.needSetup")
            return
        }
        if on, !checkStorageForRecording() {
            return
        }
        if let reason = mixer.replayEnableRecording(on) {
            status = reason
        }
    }

    /// Checks the configured drives before asking the Pro module to open one. The
    /// Pro ABI only returns a code, so a permission error would otherwise reach the
    /// deck as a bare "I/O" with no path; here the operator sees the folder and the
    /// OS reason.
    private func checkStorageForRecording() -> Bool {
        guard let current = document else { return true }
        for storage in current.storages {
            if let problem = ReplayDocument.storageProblem(storage.path) {
                status = problem
                return false
            }
        }
        return true
    }

    private func live() {
        scrubFrame = nil
        setChase(false)
        guard mixer.replayJumpToNow(channel: channel) else {
            status = L10n.t("replay.commandRefused")
            return
        }
        // Play from the edge, as the deck does: the transport takes the recording on from
        // now. Without this the live picture appears only once the poll notices the mixer
        // started the channel, and the button reads "Play" in the meantime, so a second
        // press pauses the feed the operator just asked for.
        //
        // The jump and the play are two mixer calls, and only the jump can fail: it is the
        // one that needs the recording. If it fails there is no edge to play from, so the
        // deck says why and leaves its state alone rather than claiming to be live.
        let action = ReplayTransportRules.jumpToLive()
        if mixer.replayTransport(
            channel: channel, playing: action.playing, speedMilli: speedMilli, seekFrame: action.seekFrame)
        {
            transport = action.next
            settleUntil = Date().addingTimeInterval(1.0)
        } else {
            status = L10n.t("replay.commandRefused")
        }
    }

    private func playPlaylist() {
        guard let first = clips.first else {
            status = L10n.t("replay.needClip")
            return
        }
        guard mixer.replayCue(channel: channel, clip: first) else {
            status = L10n.t("replay.cueRefused")
            return
        }
        // The playlist starts on the first clip; put the bar there before the first
        // poll so the operator sees the new position immediately.
        scrubFrame = nil
        playheadFrame = first.inFrame
        channelOutFrame = first.outFrame
        if mixer.replayTransport(
            channel: channel, playing: true, speedMilli: speedMilli, seekFrame: -1) {
            transport = ReplayTransportState(live: false, playing: true)
            settleUntil = Date().addingTimeInterval(0.8)
        } else {
            status = L10n.t("replay.playRefused")
        }
    }

    private func pausePlaylist() {
        setChase(false)
        // Pausing in place. A live channel keeps its live flag: the transport holds the
        // frame it reached, so stopping needs no re-cue and the picture stays on what the
        // operator was looking at.
        if mixer.replayTransport(
            channel: channel, playing: false, speedMilli: 0, seekFrame: -1) {
            transport = transport.live ? .atEdge : .held
            settleUntil = Date().addingTimeInterval(0.4)
        } else {
            status = L10n.t("replay.commandRefused")
        }
    }

    private func stopPlaylist() {
        live()
    }

    private func togglePlay() {
        scrubFrame = nil
        let action = ReplayTransportRules.toggle(transport)
        // A live channel pauses in place and stays live. The transport holds the frame the
        // live view reached, so the picture stops where the operator saw it instead of
        // following the write head, and pressing play again continues from that frame.
        // Leaving the edge here is what used to turn a pause into a jump to the newest
        // frame, which lost the material a slowed-down live replay had fallen behind by.
        if mixer.replayTransport(
            channel: channel, playing: action.playing, speedMilli: speedMilli, seekFrame: -1)
        {
            transport = action.next
            setChase(action.playing && !action.next.live && playingClipUid == nil)
            settleUntil = Date().addingTimeInterval(1.0)
        } else {
            // The channel never started, so the button must not say "Pause".
            status = L10n.t("replay.playRefused")
        }
    }

    /// Moves the channel by `delta` frames from where the playhead is now, stopping at
    /// the marks when both are set. A step is a look at the next frame, not a jump back
    /// to Mark In, and it must work before any mark has been taken.
    private func seekMarked(_ delta: Int64) {
        let target = ReplayDeckMath.stepTarget(
            current: displayPlayhead,
            delta: delta,
            markIn: inFrame,
            markOut: outFrame,
            range: UInt64(seekRange.lowerBound)...UInt64(seekRange.upperBound)
        )
        seekHolding(to: target, keepPlaying: false)
    }

    /// A waveform click or mark moves the picture without changing whether the channel
    /// is advancing. It still has to leave the live edge, or the next report puts the
    /// playhead back on the recording edge.
    private func seekFromWaveform(to frame: UInt64, keepPlaying: Bool = false) {
        // A waveform click is a place to look at a sound or a picture before cutting;
        // a drag while the channel is running keeps it running from the new frame.
        seekHolding(to: frame, keepPlaying: keepPlaying)
    }

    /// Leaves live follow when needed, seeks, and either holds or keeps playing.
    private func seekHolding(to frame: UInt64, keepPlaying: Bool) {
        setChase(false)
        let target = ReplayDeckMath.clampedFrame(
            frame,
            range: UInt64(seekRange.lowerBound)...UInt64(seekRange.upperBound))
        cueScratchForSeek(target: target)
        let action = ReplayTransportRules.leaveEdge(transport)
        let playing = keepPlaying && action.playing
        if mixer.replayTransport(
            channel: channel,
            playing: playing,
            speedMilli: speedMilli,
            seekFrame: Int64(target)
        ) {
            transport = playing
                ? ReplayTransportState(live: false, playing: true)
                : .held
            playheadFrame = target
            scrubFrame = nil
            settleUntil = Date().addingTimeInterval(0.4)
        } else {
            status = L10n.t("replay.seekRefused")
            scrubFrame = nil
        }
    }

    private func step(_ delta: Int64) {
        seekMarked(delta)
    }

    private func setSpeed(_ milli: Int32) {
        speedMilli = milli
        scrubFrame = nil
        // A speed preset is a playback instruction, not a seek. On a live channel a rate
        // below normal is how the view falls behind the edge, so the channel stays live
        // and drifts into slow motion. Leaving the edge here cued a scratch clip that
        // ended where it started, so the picture parked instead of slowing down.
        if !mixer.replayTransport(
            channel: channel, playing: transport.playing, speedMilli: speedMilli, seekFrame: -1) {
            status = L10n.t("replay.commandRefused")
        }
    }

    private func clipOutText(_ clip: ReplayClipInfo) -> String {
        let time = ReplayTime.timecode(clip.outFrame, fps)
        guard clipExpired(clip) else { return time }
        return time + " " + L10n.t("replay.expired")
    }

    private func clipExpired(_ clip: ReplayClipInfo) -> Bool {
        // Both reads were copied once this tick: one mixer call per OUT cell used to
        // pay for itself with every keypress, every draw and every row added.
        guard !recordingUuid.isEmpty,
              clip.recordingUuid.caseInsensitiveCompare(recordingUuid) == .orderedSame,
              let range = angleRanges[clip.angleId]
        else { return false }
        return clip.outFrame < range.first
    }

    private func jog(_ delta: Int) {
        guard delta != 0 else { return }
        seekMarked(Int64(delta))
    }

}

