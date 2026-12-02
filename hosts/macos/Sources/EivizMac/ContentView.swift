import AppKit
import EivizMixer
import SwiftUI

struct CustomWgslEdit: Identifiable {
    let id = UUID()
    let index: Int
    let text: String
}

struct ContentView: View {
    @EnvironmentObject private var mixer: MixerController
    @ObservedObject private var prefs = AppPrefs.shared
    @State private var customWgslEdit: CustomWgslEdit?
    @State private var onAirLock = OnAirLock.active

    var body: some View {
        VStack(spacing: 0) {
            topBar
            ZStack {
                VSplitView {
                    VSplitView {
                        HSplitView {
                            if mixer.isRemote && prefs.remoteVideoLayout == .multiview {
                                mainMultiviewBus
                            } else {
                                bus(title: previewTitle, color: mixer.session.settings.previewColor, kind: EIVIZ_OUTPUT_PREVIEW)
                            }
                            transitions
                                .frame(minWidth: 220, idealWidth: 260)
                            if !(mixer.isRemote && prefs.remoteVideoLayout == .multiview) {
                                bus(title: programTitle, color: mixer.session.settings.programColor, kind: EIVIZ_OUTPUT_PROGRAM)
                            }
                        }
                        lower
                    }
                    .padding(8)
                    audioBar
                        .frame(minHeight: 80)
                }
                if mixer.isRemote && !mixer.remoteConnected {
                    EivizTheme.background
                        .overlay {
                            Text(L10n.t("msg.remoteIdle"))
                                .foregroundStyle(EivizTheme.dim)
                        }
                }
            }
            statusBar
        }
        .background(EivizTheme.background)
        .foregroundStyle(EivizTheme.text)
        .preferredColorScheme(EivizTheme.colorScheme)
        .id("\(prefs.language)-\(prefs.theme)-\(prefs.localeRevision)")
        .onReceive(NotificationCenter.default.publisher(for: OnAirLock.changed)) { _ in
            onAirLock = OnAirLock.active
        }
        .sheet(isPresented: $mixer.showSettings) { SettingsView() }
        .sheet(isPresented: $mixer.showPreferences) { PreferencesView() }
        .sheet(isPresented: $mixer.showConnect) { ConnectView() }
        .sheet(isPresented: $mixer.showAddInput, onDismiss: { mixer.editingInput = nil }) {
            AddInputView(editing: mixer.editingInput)
        }
        .sheet(isPresented: $mixer.showMixingUnit, onDismiss: { mixer.editingUnit = nil }) {
            MixingUnitView(unit: mixer.editingUnit ?? mixer.selectedUnit)
        }
        .sheet(isPresented: $mixer.showSceneEditor) { SceneEditorView() }
        .sheet(isPresented: $mixer.showOverlay) { OverlayView() }
        .sheet(isPresented: $mixer.showMultiview) { MultiviewView() }
        .sheet(isPresented: $mixer.showMultiviewSlots) { MultiviewSlotsView() }
        .sheet(isPresented: $mixer.showResources) { ResourcesView() }
        .sheet(isPresented: $mixer.showLogs) { LogsView() }
        .sheet(item: $customWgslEdit) { edit in
            CustomWgslEditor(
                text: edit.text,
                onSave: { wgsl in
                    updateTransition(edit.index) { $0.customWgsl = wgsl }
                    wgsl.withCString { _ = mixer_unit_set_custom_wgsl(mixer.selectedUnitId, $0) }
                    customWgslEdit = nil
                },
                onCancel: { customWgslEdit = nil }
            )
        }
    }

    private var topBar: some View {
        HStack {
            if mixer.isRemote {
                Button(L10n.t("chrome.connect")) { mixer.showConnect = true }
                Menu {
                    ForEach(AppPrefs.shared.recentRemotes, id: \.self) { url in
                        Button(RemoteEndpoint.display(url)) {
                            mixer.connectRemote(url: url, token: KeychainStore.load(account: url))
                        }
                    }
                } label: {
                    Text("▾")
                }
                Button(L10n.t("chrome.disconnect")) { mixer.disconnectRemote() }
                    .disabled(!mixer.remoteConnected)
                Button(L10n.t("chrome.save")) { mixer.saveRemoteSession() }
                    .disabled(!mixer.remoteConnected)
                Picker("", selection: Binding(
                    get: { prefs.remoteVideoLayout },
                    set: { mixer.setRemoteVideoLayout($0) }
                )) {
                    Text(L10n.t("chrome.layoutPrvPgm")).tag(RemoteVideoLayout.previewProgram)
                    Text(L10n.t("chrome.layoutMultiview")).tag(RemoteVideoLayout.multiview)
                }
                .labelsHidden()
                .frame(maxWidth: 160)
            } else {
                Button(L10n.t("chrome.new")) { mixer.newSession() }
                    .disabled(onAirLock)
                Button(L10n.t("chrome.save")) { mixer.saveSession() }
                Menu {
                    Button(L10n.t("chrome.saveAs")) { mixer.saveSessionAs() }
                    Button(L10n.t("chrome.export")) { mixer.exportSession() }
                } label: {
                    Text("▾")
                }
                Button(L10n.t("chrome.load")) { mixer.loadSession() }
                    .disabled(onAirLock)
                Button(L10n.t("chrome.loadLast")) { mixer.loadLastSession() }
                    .disabled(onAirLock)
                Menu {
                    ForEach(AppPrefs.shared.existingSessions(), id: \.self) { path in
                        Button(URL(fileURLWithPath: path).lastPathComponent) { mixer.loadSession(path: path) }
                    }
                } label: {
                    Text("▾")
                }
            }
            Spacer()
            if !mixer.isRemote {
                Button(L10n.t("chrome.screenshot")) { mixer.snapshotProgram() }
            }
            Button(onAirLock ? L10n.t("chrome.onAirLockOn") : L10n.t("chrome.onAirLock")) {
                onAirLock.toggle()
                OnAirLock.set(onAirLock)
            }
            .help(L10n.t("msg.onAirLock"))
            Button(L10n.t("chrome.logs")) { mixer.showLogs = true }
            Button(L10n.t("chrome.settings")) { mixer.showSettings = true }
                .disabled(mixer.isRemote && !mixer.remoteConnected)
            Button(L10n.t("chrome.preferences")) { mixer.showPreferences = true }
        }
        .buttonStyle(MixerButtonStyle())
        .padding(.horizontal, 8)
        .padding(.vertical, 6)
        .background(EivizTheme.chrome)
    }

    private var transitions: some View {
        VStack(alignment: .leading, spacing: 4) {
            HStack {
                Text("Transitions").fontWeight(.bold)
                Spacer()
                Button("+") {
                    mixer.session.transitions.append(TransitionPreset())
                    mixer.tbarPresetIndex = mixer.session.transitions.count - 1
                    if let id = mixer.session.transitions.last?.id {
                        mixer.expandedTransitions.insert(id)
                    }
                }
                .buttonStyle(MixerButtonStyle())
            }
            ScrollView {
                VStack(spacing: 4) {
                    ForEach(Array(mixer.session.transitions.enumerated()), id: \.element.id) { index, preset in
                        transitionRow(index: index, preset: preset)
                    }
                }
            }
            .frame(minHeight: 80)
            .frame(maxHeight: .infinity)
            Slider(
                value: Binding(
                    get: { Double(mixer.mix) },
                    set: { mixer.setMix(Float($0)) }
                ),
                in: 0 ... 1,
                onEditingChanged: { editing in
                    mixer.tbarDragging = editing
                    if !editing { mixer.finishTBar() }
                }
            )
            .tint(mixer.session.settings.previewColor.color)
            .frame(maxWidth: .infinity)
            .padding(.horizontal, 8)
            .padding(.top, 12)
            .padding(.bottom, 16)
        }
        .padding(.horizontal, 12)
        .frame(minWidth: 220, idealWidth: 260)
    }

    private var previewTitle: String {
        if let id = mixer.previewingSceneId(for: mixer.selectedUnitId),
           let scene = mixer.session.scenes.first(where: { $0.id == id }) {
            return "PREVIEW — \(scene.name)"
        }
        return "PREVIEW"
    }

    private var programTitle: String {
        if let id = mixer.programmingSceneId(for: mixer.selectedUnitId),
           let scene = mixer.session.scenes.first(where: { $0.id == id }) {
            return "PROGRAM — \(scene.name)"
        }
        return "PROGRAM"
    }

    private func dipColorBinding(index: Int, fallback: TransitionPreset) -> Binding<Color> {
        Binding(
            get: {
                let item = mixer.session.transitions[safe: index] ?? fallback
                return Color(red: Double(item.dipR), green: Double(item.dipG), blue: Double(item.dipB))
            },
            set: { color in
                #if canImport(AppKit)
                let ns = NSColor(color)
                guard let rgb = ns.usingColorSpace(.sRGB) else { return }
                updateTransition(index) {
                    $0.dipR = Float(rgb.redComponent)
                    $0.dipG = Float(rgb.greenComponent)
                    $0.dipB = Float(rgb.blueComponent)
                    $0.dipA = 1
                }
                #endif
            }
        )
    }

    private func updateTransition(_ index: Int, _ body: (inout TransitionPreset) -> Void) {
        guard index < mixer.session.transitions.count else { return }
        body(&mixer.session.transitions[index])
    }

    private func setBezier(_ index: Int, _ x1: Float, _ y1: Float, _ x2: Float, _ y2: Float) {
        updateTransition(index) {
            $0.easing = EIVIZ_EASING_BEZIER
            $0.bezier = BezierHandles(x1: x1, y1: y1, x2: x2, y2: y2)
        }
    }

    private func bezierPresets(index: Int) -> some View {
        HStack(spacing: 4) {
            Button("Ease") { setBezier(index, 0.25, 0.1, 0.25, 1) }
            Button("In") { setBezier(index, 0.42, 0, 1, 1) }
            Button("Out") { setBezier(index, 0, 0, 0.58, 1) }
            Button("In Out") { setBezier(index, 0.42, 0, 0.58, 1) }
        }
    }

    private func bezierField(
        _ title: String,
        index: Int,
        _ keyPath: WritableKeyPath<BezierHandles, Float>,
        clampX: Bool
    ) -> some View {
        HStack {
            Text(title).font(.system(size: 11)).foregroundStyle(EivizTheme.dim).frame(width: 24, alignment: .leading)
            TextField(
                title,
                value: Binding(
                    get: {
                        Double(mixer.session.transitions[safe: index]?.bezier?[keyPath: keyPath] ?? (clampX ? 0.42 : 0))
                    },
                    set: { raw in
                        updateTransition(index) { preset in
                            if preset.bezier == nil {
                                preset.bezier = BezierHandles(x1: 0.42, y1: 0, x2: 0.58, y2: 1)
                            }
                            let next = clampX ? min(1, max(0, raw)) : raw
                            preset.bezier?[keyPath: keyPath] = Float(next)
                        }
                    }
                ),
                format: .number
            )
            .frame(width: 72)
        }
    }

    private func transitionKindGrid(index: Int, preset: TransitionPreset) -> some View {
        let selected = mixer.session.transitions[safe: index]?.kind ?? preset.kind
        let open = mixer.kindMenuGroup[preset.id] ?? TransitionCatalog.info(selected).group
        return VStack(alignment: .leading, spacing: 4) {
            HStack(spacing: 4) {
                ForEach(TransitionGroup.allCases, id: \.self) { group in
                    Button(group.title) {
                        mixer.kindMenuGroup[preset.id] = group
                    }
                    .buttonStyle(.plain)
                    .font(.system(size: 11, weight: open == group ? .semibold : .regular))
                    .foregroundStyle(open == group ? EivizTheme.text : EivizTheme.dim)
                    .frame(maxWidth: .infinity)
                    .padding(.vertical, 3)
                    .overlay(alignment: .bottom) {
                        Rectangle()
                            .fill(open == group ? mixer.session.settings.previewColor.color : Color.clear)
                            .frame(height: 2)
                    }
                }
            }
            LazyVGrid(columns: [GridItem(.flexible()), GridItem(.flexible()), GridItem(.flexible())], spacing: 4) {
                ForEach(TransitionCatalog.items(in: open)) { item in
                    Button(item.label) {
                        mixer.kindMenuGroup[preset.id] = item.group
                        updateTransition(index) {
                            $0.kind = item.kind
                            $0.softness = TransitionCatalog.defaultSoftness(item.kind)
                            $0.param = TransitionCatalog.defaultParam(item.kind)
                            let duration = TransitionCatalog.defaultDurationValue(item.kind)
                            if duration > 0 { $0.durationValue = duration }
                            if let direction = TransitionCatalog.defaultDirection(item.kind) {
                                $0.direction = direction
                            }
                            if item.kind == EIVIZ_TRANSITION_CUSTOM && ($0.customWgsl ?? "").isEmpty {
                                $0.customWgsl = CustomWgslEditor.template
                            }
                        }
                        if item.kind == EIVIZ_TRANSITION_CUSTOM {
                            let wgsl = mixer.session.transitions[safe: index]?.customWgsl
                                ?? CustomWgslEditor.template
                            wgsl.withCString { _ = mixer_unit_set_custom_wgsl(mixer.selectedUnitId, $0) }
                        }
                    }
                    .buttonStyle(MixerButtonStyle())
                    .overlay(
                        Rectangle().stroke(
                            selected == item.kind ? mixer.session.settings.previewColor.color : EivizTheme.stroke,
                            lineWidth: 1
                        )
                    )
                }
            }
        }
    }

    private func transitionRow(index: Int, preset: TransitionPreset) -> some View {
        let selected = index == mixer.tbarPresetIndex
        return HStack(alignment: .top, spacing: 4) {
            DisclosureGroup(
                isExpanded: Binding(
                    get: { mixer.expandedTransitions.contains(preset.id) },
                    set: { open in
                        if open {
                            mixer.expandedTransitions.insert(preset.id)
                        } else {
                            mixer.expandedTransitions.remove(preset.id)
                        }
                    }
                )
            ) {
                VStack(alignment: .leading, spacing: 4) {
                    transitionKindGrid(index: index, preset: preset)
                    if (mixer.session.transitions[safe: index] ?? preset).hasDuration {
                        Text("Duration").font(.system(size: 11)).foregroundStyle(EivizTheme.dim)
                        mixerUintField(Binding(
                            get: { mixer.session.transitions[safe: index]?.durationValue ?? preset.durationValue },
                            set: { value in updateTransition(index) { $0.durationValue = value } }
                        ))
                        Picker("", selection: Binding(
                            get: { mixer.session.transitions[safe: index]?.durationUnit ?? preset.durationUnit },
                            set: { value in updateTransition(index) { $0.durationUnit = value } }
                        )) {
                            Text("Frames").tag(EIVIZ_DURATION_FRAMES)
                            Text("Milliseconds").tag(EIVIZ_DURATION_MS)
                        }
                    }
                    if (mixer.session.transitions[safe: index] ?? preset).hasEasing {
                        Text("Easing").font(.system(size: 11)).foregroundStyle(EivizTheme.dim)
                        Picker("", selection: Binding(
                            get: { mixer.session.transitions[safe: index]?.easing ?? preset.easing },
                            set: { value in
                                updateTransition(index) {
                                    $0.easing = value
                                    if value == EIVIZ_EASING_BEZIER, $0.bezier == nil {
                                        $0.bezier = BezierHandles(x1: 0.42, y1: 0, x2: 0.58, y2: 1)
                                    }
                                }
                            }
                        )) {
                            Text("Linear").tag(EIVIZ_EASING_LINEAR)
                            Text("EaseIn").tag(EIVIZ_EASING_IN)
                            Text("EaseOut").tag(EIVIZ_EASING_OUT)
                            Text("EaseInOut").tag(EIVIZ_EASING_IN_OUT)
                            Text("Smoothstep").tag(EIVIZ_EASING_SMOOTHSTEP)
                            Text("Bezier").tag(EIVIZ_EASING_BEZIER)
                        }
                        if (mixer.session.transitions[safe: index] ?? preset).easing == EIVIZ_EASING_BEZIER {
                            bezierPresets(index: index)
                            bezierField("X1", index: index, \.x1, clampX: true)
                            bezierField("Y1", index: index, \.y1, clampX: false)
                            bezierField("X2", index: index, \.x2, clampX: true)
                            bezierField("Y2", index: index, \.y2, clampX: false)
                        }
                    }
                    if (mixer.session.transitions[safe: index] ?? preset).hasDirection {
                        Text("Direction").font(.system(size: 11)).foregroundStyle(EivizTheme.dim)
                        Picker("", selection: Binding(
                            get: { mixer.session.transitions[safe: index]?.direction ?? preset.direction },
                            set: { value in updateTransition(index) { $0.direction = value } }
                        )) {
                            Text("Left").tag(EIVIZ_DIR_LEFT)
                            Text("Right").tag(EIVIZ_DIR_RIGHT)
                            Text("Up").tag(EIVIZ_DIR_UP)
                            Text("Down").tag(EIVIZ_DIR_DOWN)
                        }
                    }
                    if (mixer.session.transitions[safe: index] ?? preset).hasSoftness {
                        Text(TransitionCatalog.info(mixer.session.transitions[safe: index]?.kind ?? preset.kind).softnessLabel)
                            .font(.system(size: 11)).foregroundStyle(EivizTheme.dim)
                        mixerFloatField(Binding(
                            get: { mixer.session.transitions[safe: index]?.softness ?? preset.softness },
                            set: { value in updateTransition(index) { $0.softness = max(0, value) } }
                        ))
                    }
                    if (mixer.session.transitions[safe: index] ?? preset).hasParam {
                        Text(TransitionCatalog.info(mixer.session.transitions[safe: index]?.kind ?? preset.kind).paramLabel)
                            .font(.system(size: 11)).foregroundStyle(EivizTheme.dim)
                        mixerFloatField(Binding(
                            get: { mixer.session.transitions[safe: index]?.param ?? preset.param },
                            set: { value in updateTransition(index) { $0.param = max(0, value) } }
                        ))
                    }
                    Toggle("Swap", isOn: Binding(
                        get: { mixer.session.transitions[safe: index]?.swap ?? true },
                        set: { value in updateTransition(index) { $0.swap = value } }
                    ))
                    Toggle("Keep Preview Scene", isOn: Binding(
                        get: { mixer.session.transitions[safe: index]?.keepPreview ?? true },
                        set: { value in updateTransition(index) { $0.keepPreview = value } }
                    ))
                    if (mixer.session.transitions[safe: index] ?? preset).hasDipColor {
                        Text((mixer.session.transitions[safe: index] ?? preset).kind == EIVIZ_TRANSITION_PUSH ? "Fill color" : "Dip color")
                            .font(.system(size: 11)).foregroundStyle(EivizTheme.dim)
                        ColorPicker("", selection: dipColorBinding(index: index, fallback: preset), supportsOpacity: false)
                            .labelsHidden()
                    }
                    if (mixer.session.transitions[safe: index] ?? preset).hasCustomWgsl {
                        Button((mixer.session.transitions[safe: index]?.customWgsl ?? "").isEmpty ? "Edit WGSL…" : "Edit WGSL (set)") {
                            customWgslEdit = CustomWgslEdit(
                                index: index,
                                text: mixer.session.transitions[safe: index]?.customWgsl ?? preset.customWgsl ?? ""
                            )
                        }
                    }
                    Button("−") {
                        guard mixer.session.transitions.count > 1, index < mixer.session.transitions.count else { return }
                        mixer.expandedTransitions.remove(mixer.session.transitions[index].id)
                        mixer.session.transitions.remove(at: index)
                        mixer.tbarPresetIndex = min(mixer.tbarPresetIndex, mixer.session.transitions.count - 1)
                    }
                }
                .padding(.top, 4)
            } label: {
                Text("\(preset.label)  \(preset.durationLabel)")
                    .font(.system(size: 12, weight: .semibold))
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            .padding(4)
            .overlay(
                Rectangle().stroke(selected ? mixer.session.settings.previewColor.color : EivizTheme.stroke, lineWidth: 1)
            )
            Button("TAKE") { mixer.firePreset(preset, index: index) }
                .buttonStyle(MixerButtonStyle())
        }
        .onTapGesture { mixer.tbarPresetIndex = index }
        .onAppear {
            if preset.kind == EIVIZ_TRANSITION_STINGER {
                updateTransition(index) { $0.kind = EIVIZ_TRANSITION_FADE }
            }
        }
    }

    private var lower: some View {
        VStack(spacing: 8) {
            if mixer.selectedVideoId != nil {
                videoBar
            }
            HSplitView {
                VStack(alignment: .leading) {
                    Text("Inputs").fontWeight(.bold)
                    CatalogTabBar(input: true)
                    List(selection: $mixer.selectedInputId) {
                        ForEach(mixer.session.inputs.filter { mixer.inputFilter.matchesInput($0) }) { input in
                            HStack(spacing: 2) {
                                Text(input.listLabel(in: mixer.session, localFiles: !mixer.isRemote))
                                    .frame(maxWidth: .infinity, alignment: .leading)
                                Button {
                                    mixer.moveInput(id: input.id, delta: -1)
                                } label: {
                                    Image(systemName: "chevron.up")
                                        .font(.system(size: 9))
                                }
                                .buttonStyle(.borderless)
                                .disabled(mixer.inputFilter != .all)
                                .accessibilityLabel(L10n.t("input.moveUp"))
                                Button {
                                    mixer.moveInput(id: input.id, delta: 1)
                                } label: {
                                    Image(systemName: "chevron.down")
                                        .font(.system(size: 9))
                                }
                                .buttonStyle(.borderless)
                                .disabled(mixer.inputFilter != .all)
                                .accessibilityLabel(L10n.t("input.moveDown"))
                            }
                            .tag(input.id)
                            .contentShape(Rectangle())
                            .contextMenu {
                                    Button(L10n.t("input.relinkFolder")) { mixer.relinkMedia() }
                                    Button(L10n.t("input.relinkFile")) { mixer.relinkInputFile(input) }
                                    Button(L10n.t("input.showInExplorer")) { mixer.showInputInFinder(input) }
                                }
                        }
                    }
                    .scrollContentBackground(.hidden)
                    .background(EivizTheme.list)
                    HStack {
                        Button("Add") {
                            mixer.editingInput = nil
                            mixer.showAddInput = true
                        }
                        Button("Edit") {
                            guard let id = mixer.selectedInputId,
                                  let input = mixer.session.inputs.first(where: { $0.id == id })
                            else { return }
                            mixer.editingInput = input
                            mixer.showAddInput = true
                        }
                        if !mixer.isRemote {
                            Button("Preview") { mixer.previewSelectedInput() }
                            Button(L10n.t("chrome.screenshot")) { mixer.snapshotSelectedInput() }
                        }
                        Button("Delete") { mixer.deleteSelectedInput() }
                    }
                    .buttonStyle(MixerButtonStyle())
                }
                .frame(minWidth: 160)
                VStack(alignment: .leading) {
                    HStack {
                        Text("Scenes").fontWeight(.bold)
                        Spacer()
                        Button("+") { mixer.addScene() }
                        Button("−") { mixer.removeScene() }
                        Button("Edit") {
                            mixer.openSceneEditor(mixer.session.scenes.first { $0.id == mixer.selectedSceneId })
                        }
                    }
                    .buttonStyle(MixerButtonStyle())
                    CatalogTabBar(input: false)
                    ScrollView {
                        WrapFlowLayout(spacing: 8) {
                            ForEach(mixer.session.scenes.filter { mixer.sceneFilter.matchesScene($0) }) { scene in
                                sceneTile(scene)
                            }
                        }
                        .padding(.leading, 12)
                        .padding(.trailing, 8)
                        .frame(maxWidth: .infinity, alignment: .leading)
                    }
                    .scrollClipDisabled()
                }
                .padding(.leading, 8)
            }
            .frame(maxHeight: .infinity)
        }
    }

    private func sceneTile(_ scene: SceneEntry) -> some View {
        let preview = mixer.previewingSceneId(for: mixer.selectedUnitId) == scene.id
        let program = mixer.programmingSceneId(for: mixer.selectedUnitId) == scene.id
        let number = (mixer.session.scenes.firstIndex(where: { $0.id == scene.id }) ?? 0) + 1
        let video = mixer.sceneVideo(scene)
        return EquatableView(content: ScenePreviewTile(
            sceneId: scene.id,
            gpuId: scene.gpuId,
            name: scene.name,
            number: number,
            preview: preview,
            program: program,
            selected: mixer.selectedSceneId == scene.id,
            previewCollapsed: mixer.isRemote || scene.previewCollapsed,
            interval: mixer.session.settings.resolvedPresentInterval,
            loopOn: video?.videoLoop == true,
            playing: mixer.scenePlaying(scene),
            muted: mixer.sceneInputs(scene).allSatisfy(\.mute),
            hasVideo: video != nil,
            previewColor: mixer.session.settings.previewColor.color,
            programColor: mixer.session.settings.programColor.color,
            inactiveColor: mixer.session.settings.inactiveColor.color,
            showThumb: !mixer.isRemote,
            onPreview: { mixer.previewScene(scene) },
            onCut: { mixer.cutScene(scene) },
            onLoop: { mixer.toggleSceneLoop(scene) },
            onPlay: { mixer.toggleScenePlay(scene) },
            onAudio: { mixer.toggleSceneAudio(scene) },
            onOpenPreview: { mixer.openInputPreview(inputId: scene.gpuId, name: scene.name) },
            onEdit: { mixer.openSceneEditor(scene) },
            onDelete: { mixer.deleteScene(scene) },
            onCollapse: { if !mixer.isRemote { mixer.toggleSceneCollapsed(scene.id) } },
            onSnapshot: mixer.isRemote ? nil : { mixer.snapshotScene(scene) }
        ))
    }

    private var videoBar: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(mixer.videoTitle).fontWeight(.bold)
            HStack {
                Slider(value: $mixer.videoFraction, in: 0 ... 1) { editing in
                    if !editing { mixer.videoSeek(mixer.videoFraction) }
                }
                Button("Restart") { mixer.videoRestart() }
                Button(mixer.videoPlaying ? "❚❚" : "▶") { mixer.videoPlayToggle() }
            }
            .buttonStyle(MixerButtonStyle())
        }
        .padding(8)
        .background(EivizTheme.videoBar)
    }

    private var audioBar: some View {
        HStack(alignment: .bottom, spacing: 12) {
            HSplitView {
                HStack(alignment: .top, spacing: 10) {
                    Text("Audio")
                        .fontWeight(.bold)
                        .fixedSize()
                        .padding(.top, 1)
                    ForEach(mixer.session.units) { unit in
                        meter(title: unit.name, unitId: unit.id)
                    }
                    ForEach(mixer.session.inputs) { input in
                        inputMeter(input)
                    }
                    Spacer(minLength: 0)
                }
                HStack(alignment: .bottom, spacing: 12) {
                    Spacer(minLength: 0)
                    ForEach(mixer.session.overlays) { slot in
                        Toggle(isOn: Binding(
                            get: {
                                mixer.session.units.first { $0.id == mixer.selectedUnitId }?
                                    .overlaysOnAir.contains(slot.id) ?? false
                            },
                            set: { mixer.setOverlayEnabled(slot.id, enabled: $0) }
                        )) {
                            Text(overlayName(slot))
                        }
                        .toggleStyle(OnOffToggleStyle())
                    }
                    StreamStripsView()
                }
                .frame(minWidth: 80)
            }
            Menu {
                if mixer.isRemote {
                    Button(L10n.t("chrome.multiview")) { mixer.openMultiviewSettings() }
                } else {
                    ForEach(mixer.session.multiviews) { layout in
                        Button(layout.name) { mixer.openMultiviewWindow(layout) }
                    }
                    Divider()
                    Button(L10n.t("chrome.newMultiview")) { mixer.openNewMultiview() }
                }
            } label: {
                Text(L10n.t("chrome.multiview"))
            }
            .buttonStyle(MixerButtonStyle())
            Button(L10n.t("chrome.stream")) {
                mixer.settingsCategory = 3
                mixer.showSettings = true
            }
            .buttonStyle(MixerButtonStyle())
            Button(L10n.t("chrome.overlay")) { mixer.openOverlay() }
                .buttonStyle(MixerButtonStyle())
            if mixer.hasReplayInput {
                // One entry: the deck opens the recording settings itself.
                Button(L10n.t("chrome.replay")) { mixer.openReplay() }
                    .buttonStyle(MixerButtonStyle())
            }
        }
        .padding(8)
        .background(EivizTheme.panel)
    }

    private func overlayName(_ slot: OverlaySlot) -> String {
        if slot.sourceKind == .input {
            return mixer.session.inputs.first { $0.id == slot.sceneGpuId }?.listLabel(in: mixer.session, localFiles: !mixer.isRemote) ?? "Input"
        }
        return mixer.session.scenes.first { $0.gpuId == slot.sceneGpuId }?.name ?? "Scene"
    }

    /// Width shared by every mixer strip so the meters line up across channels.
    private var channelWidth: CGFloat { 112 }
    private var channelMeterHeight: CGFloat { 88 }

    private func meter(title: String, unitId: UInt64) -> some View {
        let peak = mixer.peaks[EIVIZ_AUDIO_BUS_PEAK_BASE | unitId] ?? (0, 0)
        let listening = mixer.session.headphoneListenKind == 1 && mixer.session.headphoneListenId == unitId
        let unit = mixer.session.units.first { $0.id == unitId }
        let gain = unit?.audio.gain ?? 1
        return VStack(alignment: .center, spacing: 4) {
            Text(title)
                .font(.system(size: 10))
                .lineLimit(1)
                .truncationMode(.tail)
                .frame(maxWidth: .infinity, alignment: .center)
                .help(title)
            AudioLevelFader(
                left: peak.0,
                right: peak.1,
                gain: gain,
                height: channelMeterHeight,
                onSet: { value in
                    mixer.applyUnitBusAudio(
                        unitId: unitId,
                        gain: value,
                        mute: mixer.session.units.first { $0.id == unitId }?.audio.mute ?? false,
                        persist: false
                    )
                },
                onEnd: {
                    mixer.applyUnitBusAudio(
                        unitId: unitId,
                        gain: mixer.session.units.first { $0.id == unitId }?.audio.gain ?? 1,
                        mute: mixer.session.units.first { $0.id == unitId }?.audio.mute ?? false,
                        persist: true
                    )
                }
            )
            faderLabel(gain)
            HStack(spacing: 2) {
                listenButton(on: listening) {
                    mixer.toggleHeadphoneListen(kind: 1, id: unitId)
                }
                muteButton(on: unit?.audio.mute == true) {
                    let muted = mixer.session.units.first { $0.id == unitId }?.audio.mute ?? false
                    mixer.applyUnitBusAudio(
                        unitId: unitId,
                        gain: mixer.session.units.first { $0.id == unitId }?.audio.gain ?? 1,
                        mute: !muted,
                        persist: true
                    )
                }
            }
        }
        .frame(width: channelWidth, alignment: .leading)
    }

    private func inputMeter(_ input: InputEntry) -> some View {
        let pre = mixer.peaks[input.id] ?? (0, 0)
        let current = mixer.session.inputs.first { $0.id == input.id }
        let gain = current?.gain ?? input.gain
        let mute = current?.mute ?? input.mute
        let peak = AudioMeter.post(left: pre.0, right: pre.1, gain: gain, mute: mute)
        return VStack(alignment: .center, spacing: 4) {
            HStack(spacing: 2) {
                Text(input.listLabel(in: mixer.session, localFiles: !mixer.isRemote))
                    .font(.system(size: 10))
                    .lineLimit(1)
                    .truncationMode(.tail)
                    .help(input.listLabel(in: mixer.session, localFiles: !mixer.isRemote))
                Spacer(minLength: 0)
                Button {
                    mixer.openAudioInput(input)
                } label: {
                    Image(systemName: "gearshape")
                        .font(.system(size: 9))
                }
                .buttonStyle(.plain)
                .help(L10n.t("audio.settings"))
            }
            .frame(maxWidth: .infinity)
            AudioLevelFader(
                left: peak.0,
                right: peak.1,
                gain: gain,
                height: channelMeterHeight,
                onSet: { value in
                    mixer.applyInputAudio(id: input.id, units: current?.audioUnits ?? input.audioUnits, gain: value, mute: mute)
                },
                onEnd: {}
            )
            faderLabel(gain)
            WrapFlowLayout(spacing: 2, minWidth: channelWidth) {
                listenButton(on: mixer.session.headphoneListenKind == 2 && mixer.session.headphoneListenId == input.id) {
                    mixer.toggleHeadphoneListen(kind: 2, id: input.id)
                }
                muteButton(on: mute) {
                    mixer.applyInputAudio(
                        id: input.id,
                        units: current?.audioUnits ?? input.audioUnits,
                        gain: current?.gain ?? input.gain,
                        mute: !(current?.mute ?? input.mute)
                    )
                }
                if input.kind != .mix {
                    ForEach(mixer.session.units) { unit in
                        let on = input.audioUnits.contains(unit.id) || mixer.inputFollows(input.id, unit: unit)
                        Button {
                            let turningOff = on
                            var routes = input.audioUnits
                            if turningOff {
                                routes.removeAll { $0 == unit.id }
                                mixer.clearAudioFollow(inputId: input.id, unitId: unit.id)
                            } else if !routes.contains(unit.id) {
                                routes.append(unit.id)
                            }
                            mixer.applyInputAudio(id: input.id, units: routes, gain: input.gain, mute: input.mute)
                        } label: {
                            Text("MU\(unit.id)")
                        }
                        .buttonStyle(OnOffButtonStyle(on: on, compact: true))
                        .help(L10n.format("audio.routeTip", unit.name))
                    }
                }
            }
        }
        .frame(width: channelWidth, alignment: .leading)
        .onTapGesture(count: 2) {
            mixer.openAudioInput(input)
        }
    }

    private func faderLabel(_ gain: Float) -> some View {
        Text(AudioMeter.dbLabel(gain))
            .font(.system(size: 9))
            .monospacedDigit()
            .foregroundStyle(EivizTheme.dim)
            .frame(width: 52, alignment: .center)
            .help(L10n.t("audio.gain"))
    }

    private func muteButton(on: Bool, action: @escaping () -> Void) -> some View {
        Button("M", action: action)
            .buttonStyle(OnOffButtonStyle(on: on, compact: true))
            .help(L10n.t("audio.mute"))
    }

    private func listenButton(on: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: "headphones")
                .font(.system(size: 11))
        }
        .buttonStyle(OnOffButtonStyle(on: on, compact: true))
        .help(L10n.t(on ? "audio.listening" : "audio.listen"))
    }

    private var mixUnitBar: some View {
        HStack(spacing: 8) {
            Text(L10n.t("chrome.mixingUnit"))
                .lineLimit(1)
                .fixedSize()
            Picker("", selection: $mixer.selectedUnitId) {
                ForEach(mixer.session.units) { unit in
                    Text(unit.displayName)
                        .lineLimit(1)
                        .tag(unit.id)
                }
            }
            .frame(minWidth: 220, idealWidth: 280)
            .fixedSize(horizontal: true, vertical: true)
            Button(L10n.t("chrome.add")) { mixer.addUnit() }
                .fixedSize()
            Button(L10n.t("chrome.edit")) {
                mixer.editingUnit = mixer.selectedUnit
                mixer.showMixingUnit = true
            }
            .fixedSize()
            Button(L10n.t("chrome.delete")) { mixer.deleteUnit() }
                .fixedSize()
            Button(L10n.t("chrome.open")) { mixer.openSwitcher() }
                .fixedSize()
        }
        .lineLimit(1)
        .fixedSize(horizontal: true, vertical: true)
        .buttonStyle(MixerButtonStyle())
    }

    private var statusBar: some View {
        HStack(spacing: 8) {
            if !mixer.isRemote || mixer.remoteConnected {
                mixUnitBar
                    .layoutPriority(1)
            }
            Spacer(minLength: 8)
            if !mixer.warnText.isEmpty {
                Text(mixer.warnText)
                    .foregroundStyle(EivizTheme.warn)
                    .lineLimit(1)
                    .truncationMode(.tail)
            }
            if !mixer.errorText.isEmpty {
                Text(mixer.errorText)
                    .foregroundStyle(EivizTheme.warn)
                    .lineLimit(1)
                    .truncationMode(.tail)
            }
            Text(mixer.resourceText)
                .foregroundStyle(EivizTheme.hud)
                .lineLimit(1)
                .contentShape(Rectangle())
                .onTapGesture { mixer.showResources = true }
                .help(L10n.t("chrome.resources"))
        }
        .font(.system(size: 12))
        .lineLimit(1)
        .fixedSize(horizontal: false, vertical: true)
        .padding(.horizontal, 8)
        .padding(.vertical, 4)
        .background(EivizTheme.statusBar)
    }

    private var mainMultiviewBus: some View {
        VStack(spacing: 0) {
            HStack {
                Text(L10n.t("chrome.multiview"))
                    .font(.system(size: 13, weight: .bold))
                Spacer()
                Picker("", selection: Binding(
                    get: { mixer.selectedRemoteMultiview() },
                    set: { mixer.setRemoteMultiview($0) }
                )) {
                    ForEach(multiviewItems(), id: \.self) { item in
                        Text(item.label).tag(item)
                    }
                }
                .labelsHidden()
                .frame(maxWidth: 220)
            }
            .frame(maxWidth: .infinity)
            .padding(.vertical, 6)
            .padding(.horizontal, 8)
            .background(EivizTheme.chrome)
            MetalPreviewRepresentable(role: mixer.surfaceRoleMainMultiview())
                .frame(minWidth: 320, minHeight: 180)
        }
        .aspectRatio(
            CGFloat(mixer.selectedUnit.width) / max(1, CGFloat(mixer.selectedUnit.height)),
            contentMode: .fit
        )
        .background(Rectangle().stroke(EivizTheme.chrome, lineWidth: 2))
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    private func bus(title: String, color: RgbColor, kind: UInt32) -> some View {
        let preview = kind == EIVIZ_OUTPUT_PREVIEW
        return VStack(spacing: 0) {
            HStack {
                Text(title)
                    .font(.system(size: 13, weight: .bold))
                    .foregroundStyle(color.headerForeground)
                if mixer.isRemote {
                    Spacer()
                    Picker("", selection: Binding(
                        get: { mixer.selectedRemoteVideo(preview: preview) },
                        set: { mixer.setRemoteVideo(preview: preview, item: $0) }
                    )) {
                        ForEach(videoItems(preview: preview), id: \.self) { item in
                            Text(item.label).tag(item)
                        }
                    }
                    .labelsHidden()
                    .frame(maxWidth: 220)
                }
            }
            .frame(maxWidth: .infinity)
            .padding(.vertical, 6)
            .padding(.horizontal, 8)
            .background(color.color)
            MetalPreviewRepresentable(role: mixer.surfaceRole(kind: kind))
                .frame(minWidth: 320, minHeight: 180)
        }
        .aspectRatio(
            CGFloat(mixer.selectedUnit.width) / max(1, CGFloat(mixer.selectedUnit.height)),
            contentMode: .fit
        )
        .background(Rectangle().stroke(color.color, lineWidth: 2))
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    private func videoItems(preview: Bool) -> [RemoteVideoItem] {
        _ = mixer.remoteVideoCatalogEpoch
        var items = mixer.remoteVideoItems()
        let selected = mixer.selectedRemoteVideo(preview: preview)
        if !items.contains(selected) {
            items.insert(selected, at: min(1, items.count))
        }
        return items
    }

    private func multiviewItems() -> [RemoteVideoItem] {
        _ = mixer.remoteVideoCatalogEpoch
        var items = mixer.remoteVideoItems()
        let selected = mixer.selectedRemoteMultiview()
        if !items.contains(selected) {
            items.insert(selected, at: min(1, items.count))
        }
        return items
    }
}

private extension Array {
    subscript(safe index: Int) -> Element? {
        indices.contains(index) ? self[index] : nil
    }
}
