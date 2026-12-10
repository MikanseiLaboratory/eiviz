import EivizMixer
import Foundation

enum InputKind: String, Codable, CaseIterable {
    case color = "Color"
    case bars = "Bars"
    case black = "Black"
    case still = "Still"
    case video = "Video"
    case omt = "OMT"
    case ndi = "NDI"
    case uvc = "UVC"
    case desktop = "Desktop"
    case mix = "Mix"
    case audio = "Audio"
    case deckLink = "DeckLink"
    case replay = "Replay"

    var category: String {
        switch self {
        case .color, .bars, .black: return "Colours"
        case .still: return "Still"
        case .video: return "Video"
        case .omt: return "OMT"
        case .ndi: return "NDI®"
        case .uvc: return "UVC"
        case .desktop: return "Desktop"
        case .mix: return "Mix"
        case .audio: return "Audio"
        case .deckLink: return "DeckLink"
        case .replay: return "Replay"
        }
    }

    init(from decoder: Decoder) throws {
        let raw = try decoder.singleValueContainer().decode(String.self)
        switch raw {
        case "OMT", "Omt": self = .omt
        case "NDI", "Ndi": self = .ndi
        case "UVC", "Uvc": self = .uvc
        case "Desktop", "desktop": self = .desktop
        case "DeckLink", "deckLink", "decklink": self = .deckLink
        default:
            guard let value = InputKind(rawValue: raw) else {
                throw DecodingError.dataCorrupted(
                    .init(codingPath: decoder.codingPath, debugDescription: "Unknown InputKind \(raw)")
                )
            }
            self = value
        }
    }

    func encode(to encoder: Encoder) throws {
        var container = encoder.singleValueContainer()
        try container.encode(rawValue)
    }

    static let tabKinds: [InputKind] = [.color, .still, .video, .omt, .ndi, .uvc, .deckLink, .mix, .audio, .replay]

    static func deckLinkInputAllowed() -> Bool {
        #if os(macOS)
        // The Pro module can report DeckLink support, but the macOS build has no
        // DeckLink backend. Never offer a category that cannot capture here.
        return false
        #else
        var caps = EivizCapabilities()
        guard mixer_capabilities(&caps) == 0 else { return false }
        return caps.decklink_linked != 0 && caps.decklink_input_limit != 0
        #endif
    }

    /// Instant Replay needs a Professional license and the Pro module.
    static func replayAllowed() -> Bool {
        var caps = EivizCapabilities()
        guard mixer_capabilities(&caps) == 0 else { return false }
        return caps.replay_linked != 0 && caps.replay_channel_limit != 0
    }

    var hasVideo: Bool { self != .audio }

    func sameCategory(as other: InputKind) -> Bool {
        self == other || (isColour && other.isColour)
    }

    var isColour: Bool {
        switch self {
        case .color, .bars, .black: return true
        default: return false
        }
    }
}

enum MixSource: String, Codable {
    case muPreview = "MuPreview"
    case muProgram = "MuProgram"
    case sessionMultiview = "SessionMultiview"

    var sourceKind: UInt32 {
        switch self {
        case .muPreview: return EIVIZ_SRC_KIND_MU_PREVIEW
        case .sessionMultiview: return EIVIZ_SRC_KIND_MU_MULTIVIEW
        case .muProgram: return EIVIZ_SRC_KIND_MU_PROGRAM
        }
    }
}

enum BandwidthSave: String, Codable {
    case alwaysLow = "AlwaysLow"
    case notOnProgram = "NotOnProgram"
    case notOnPreviewOrProgram = "NotOnPreviewOrProgram"
    case alwaysFull = "AlwaysFull"

    var rawUInt: UInt32 {
        switch self {
        case .alwaysLow: return 0
        case .notOnProgram: return 1
        case .notOnPreviewOrProgram: return 2
        case .alwaysFull: return 3
        }
    }
}

enum OmtQuality: String, Codable {
    case `default` = "Default"
    case low = "Low"
    case medium = "Medium"
    case high = "High"

    var rawUInt: UInt32 {
        switch self {
        case .default: return 0
        case .low: return 1
        case .medium: return 50
        case .high: return 100
        }
    }
}

enum NdiQualityPolicy: String, Codable, CaseIterable {
    case program = "Program"
    case programPreview = "ProgramPreview"
    case alwaysFull = "AlwaysFull"
    case alwaysReduced = "AlwaysReduced"

    var rawUInt: UInt32 {
        switch self {
        case .programPreview: return 0
        case .program: return 1
        case .alwaysFull: return 2
        case .alwaysReduced: return 3
        }
    }

    var label: String {
        switch self {
        case .programPreview: return "Full on PGM or PVW"
        case .program: return "Full on PGM only"
        case .alwaysFull: return "Always full"
        case .alwaysReduced: return "Always reduced"
        }
    }
}

enum OutputTransport: String, Codable, Hashable {
    case omt = "Omt"
    case ndi = "Ndi"
    case deckLink = "DeckLink"
    case rtmp = "Rtmp"
    var rawValueU32: UInt32 {
        switch self {
        case .omt: return 0
        case .ndi: return 1
        case .deckLink: return 2
        case .rtmp: return 3
        }
    }
}

enum OutputSourceKind: String, Codable {
    case scene = "Scene"
    case muPreview = "MuPreview"
    case muProgram = "MuProgram"
    case multiview = "Multiview"
    case input = "Input"
    var rawValueU32: UInt32 {
        switch self {
        case .scene: return 0
        case .muPreview: return 1
        case .muProgram: return 2
        case .multiview: return 3
        case .input: return 4
        }
    }
}

enum MvSlotKind: String, Codable {
    case none = "None"
    case input = "Input"
    case scene = "Scene"
    case muPreview = "MuPreview"
    case muProgram = "MuProgram"

    func encoded(_ sourceId: UInt64) -> UInt64 {
        switch self {
        case .none: return 0
        case .input, .scene: return sourceId
        case .muPreview: return EIVIZ_MU_SOURCE_FLAG | EIVIZ_MU_BUS_PREVIEW | (sourceId & EIVIZ_MU_ID_MASK)
        case .muProgram: return EIVIZ_MU_SOURCE_FLAG | (sourceId & EIVIZ_MU_ID_MASK)
        }
    }
}

enum AudioCaptureMode: String, Codable, Hashable {
    case mic = "Mic"
    case endpointLoopback = "EndpointLoopback"
    case processLoopback = "ProcessLoopback"
    var rawUInt: UInt32 {
        switch self {
        case .mic: return 0
        case .endpointLoopback: return 1
        case .processLoopback: return 2
        }
    }
}

enum AudioDeviceKind: String, Codable, Hashable {
    case none = "None"
    case wasapi = "Wasapi"
    case asio = "Asio"
    case coreAudio = "CoreAudio"
    var rawUInt: UInt32 {
        switch self {
        case .none: return 0
        case .wasapi: return 1
        case .asio: return 2
        case .coreAudio: return 3
        }
    }
}

enum AudioLinkMode: String, Codable {
    case follow = "Follow"
    case independent = "Independent"
    var rawUInt: UInt32 { self == .independent ? 1 : 0 }
}

enum InternalColorFormat: String, Codable {
    case uyvy = "Uyvy"
    case bgra = "Bgra"
}

struct MvSlot: Codable, Equatable {
    var kind: MvSlotKind = .none
    var sourceId: UInt64 = 0
    var labelFollow: Bool = true
    var label: String = ""

    enum CodingKeys: String, CodingKey {
        case kind, sourceId, labelFollow, label
    }

    init(kind: MvSlotKind = .none, sourceId: UInt64 = 0, labelFollow: Bool = true, label: String = "") {
        self.kind = kind
        self.sourceId = sourceId
        self.labelFollow = labelFollow
        self.label = label
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        kind = try container.decodeIfPresent(MvSlotKind.self, forKey: .kind) ?? .none
        sourceId = try container.decodeIfPresent(UInt64.self, forKey: .sourceId) ?? 0
        labelFollow = try container.decodeIfPresent(Bool.self, forKey: .labelFollow) ?? true
        label = try container.decodeIfPresent(String.self, forKey: .label) ?? ""
    }
}

enum VideoPlayWhen: String, Codable, Hashable {
    case never = "Never"
    case onActive = "OnActive"
    case onPreview = "OnPreview"
    case always = "Always"
}

enum VideoTriggerWhen: String, Codable, Hashable {
    case never = "Never"
    case onActive = "OnActive"
    case onDeactivated = "OnDeactivated"
    case onPreview = "OnPreview"
}

/// Which decoder a video file or UVC camera may use. `Auto` keeps the OS default,
/// `accelerated` requires VideoToolbox, and `cpu` keeps the frames on the CPU. The
/// Media Foundation and Vulkan Video kinds exist for Windows sessions; macOS reads
/// them as accelerated.
enum InputDecodePath: String, Codable, CaseIterable {
    case auto = "Auto"
    case accelerated = "Accelerated"
    case cpu = "Cpu"
    case mediaFoundation = "MediaFoundation"
    case vulkanVideo = "VulkanVideo"

    var mixerPath: MixerFFI.VideoDecodePath {
        switch self {
        case .auto: .auto
        case .accelerated, .mediaFoundation, .vulkanVideo: .accelerated
        case .cpu: .cpu
        }
    }

    /// Options the macOS host can offer: VideoToolbox on or off, or the OS default.
    static var macOSChoices: [InputDecodePath] { [.auto, .accelerated, .cpu] }

    var labelKey: String {
        switch self {
        case .auto: "settings.decodeAuto"
        case .accelerated, .mediaFoundation, .vulkanVideo: "settings.decodeHardware"
        case .cpu: "settings.decodeSoftware"
        }
    }
}

struct InputEntry: Identifiable, Codable, Hashable {
    var id: UInt64
    var name: String
    var kind: InputKind
    var pathOrAddress: String?
    var colorR: Float = 1
    var colorG: Float = 0
    var colorB: Float = 0
    var scroll: Bool = false
    var toneHz: Float = 0
    var toneLevelDbfs: Float = -20
    var audioUnits: [UInt64] = [1]
    var gain: Float = 1
    var mute: Bool = false
    var useGpu: Bool = false
    var omtDecodeExact: Bool = false
    var frameBufferFrames: UInt32 = 1
    var bandwidthSave: BandwidthSave = .notOnPreviewOrProgram
    /// Decoder choice for video files and UVC cameras.
    var decodePath: InputDecodePath = .auto
    var keepFullOnMultiview: Bool = false
    var omtQuality: OmtQuality = .default
    var ndiQualityPolicy: NdiQualityPolicy = .programPreview
    var videoLoop: Bool = true
    var videoPlayWhen: VideoPlayWhen = .never
    var videoRestartWhen: VideoTriggerWhen = .never
    var videoPauseWhen: VideoTriggerWhen = .never
    var guid: String = UUID().uuidString
    var captureWidth: UInt32 = 0
    var captureHeight: UInt32 = 0
    var captureFpsNum: UInt32 = 0
    var captureFpsDen: UInt32 = 0
    /// Draw the OS cursor in a desktop capture (Windows only).
    var desktopCursor: Bool = true
    var tags: [String] = []
    var mixSource: MixSource = .muProgram
    var mixTargetId: UInt64 = 0
    var audioCaptureMode: AudioCaptureMode = .mic
    var audioDeviceKind: AudioDeviceKind = .coreAudio
    var audioDeviceId: String = ""
    var audioMapLeft: Int32 = 0
    var audioMapRight: Int32 = 1
    var audioProcessExe: String = ""
    var audioProcessAumid: String = ""
    var decklinkMode: String = ""
    var isBuiltin: Bool { id <= EIVIZ_SRC_BLUE }
    var videoStartsPlaying: Bool { videoPlayWhen == .never || videoPlayWhen == .always }

    var isMissingMedia: Bool {
        guard kind == .still || kind == .video else { return false }
        guard let path = pathOrAddress, !path.isEmpty else { return true }
        return !FileManager.default.fileExists(atPath: path)
    }

    func listLabel(in session: MixerSessionData, localFiles: Bool = false) -> String {
        let name = localFiles && isMissingMedia
            ? "\(name) (\(L10n.t("input.invalid")))"
            : name
        let number = (session.inputs.firstIndex(where: { $0.id == id }) ?? 0) + 1
        return "\(number). \(name)"
    }

    enum CodingKeys: String, CodingKey {
        case id, name, kind, pathOrAddress, colorR, colorG, colorB, scroll, toneHz, toneLevelDbfs
        case audioUnits, gain, mute, useGpu, omtDecodeExact, frameBufferFrames, bandwidthSave, decodePath
        case keepFullOnMultiview, omtQuality, ndiQualityPolicy
        case videoLoop, videoPlayWhen, videoRestartWhen, videoPauseWhen
        case guid, captureWidth, captureHeight, captureFpsNum, captureFpsDen, tags
        case desktopCursor
        case mixSource, mixTargetId
        case audioCaptureMode, audioDeviceKind, audioDeviceId, audioMapLeft, audioMapRight
        case audioProcessExe, audioProcessAumid, decklinkMode
    }

    init(
        id: UInt64,
        name: String,
        kind: InputKind,
        pathOrAddress: String? = nil,
        colorR: Float = 1,
        colorG: Float = 0,
        colorB: Float = 0,
        scroll: Bool = false,
        toneHz: Float = 0,
        toneLevelDbfs: Float = -20,
        audioUnits: [UInt64] = [1],
        gain: Float = 1,
        mute: Bool = false,
        useGpu: Bool = false,
        omtDecodeExact: Bool = false,
        frameBufferFrames: UInt32 = 1,
        bandwidthSave: BandwidthSave = .notOnPreviewOrProgram,
        decodePath: InputDecodePath = .auto,
        keepFullOnMultiview: Bool = false,
        omtQuality: OmtQuality = .default,
        ndiQualityPolicy: NdiQualityPolicy = .programPreview,
        videoLoop: Bool = true,
        videoPlayWhen: VideoPlayWhen = .never,
        videoRestartWhen: VideoTriggerWhen = .never,
        videoPauseWhen: VideoTriggerWhen = .never
    ) {
        self.id = id
        self.name = name
        self.kind = kind
        self.pathOrAddress = pathOrAddress
        self.colorR = colorR
        self.colorG = colorG
        self.colorB = colorB
        self.scroll = scroll
        self.toneHz = toneHz
        self.toneLevelDbfs = toneLevelDbfs
        self.audioUnits = audioUnits
        self.gain = gain
        self.mute = mute
        self.useGpu = useGpu
        self.omtDecodeExact = omtDecodeExact
        self.frameBufferFrames = frameBufferFrames
        self.bandwidthSave = bandwidthSave
        self.decodePath = decodePath
        self.keepFullOnMultiview = keepFullOnMultiview
        self.omtQuality = omtQuality
        self.ndiQualityPolicy = ndiQualityPolicy
        self.videoLoop = videoLoop
        self.videoPlayWhen = videoPlayWhen
        self.videoRestartWhen = videoRestartWhen
        self.videoPauseWhen = videoPauseWhen
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        id = try container.decode(UInt64.self, forKey: .id)
        name = try container.decode(String.self, forKey: .name)
        kind = try container.decode(InputKind.self, forKey: .kind)
        pathOrAddress = try container.decodeIfPresent(String.self, forKey: .pathOrAddress)
        colorR = try container.decodeIfPresent(Float.self, forKey: .colorR) ?? 1
        colorG = try container.decodeIfPresent(Float.self, forKey: .colorG) ?? 0
        colorB = try container.decodeIfPresent(Float.self, forKey: .colorB) ?? 0
        scroll = try container.decodeIfPresent(Bool.self, forKey: .scroll) ?? false
        toneHz = try container.decodeIfPresent(Float.self, forKey: .toneHz) ?? 0
        toneLevelDbfs = try container.decodeIfPresent(Float.self, forKey: .toneLevelDbfs) ?? -20
        audioUnits = try container.decodeIfPresent([UInt64].self, forKey: .audioUnits) ?? []
        gain = try container.decodeIfPresent(Float.self, forKey: .gain) ?? 1
        mute = try container.decodeIfPresent(Bool.self, forKey: .mute) ?? false
        useGpu = try container.decodeIfPresent(Bool.self, forKey: .useGpu) ?? false
        omtDecodeExact = try container.decodeIfPresent(Bool.self, forKey: .omtDecodeExact) ?? false
        frameBufferFrames = try container.decodeIfPresent(UInt32.self, forKey: .frameBufferFrames) ?? 1
        bandwidthSave = try container.decodeIfPresent(BandwidthSave.self, forKey: .bandwidthSave) ?? .notOnPreviewOrProgram
        decodePath = try container.decodeIfPresent(InputDecodePath.self, forKey: .decodePath) ?? .auto
        keepFullOnMultiview = try container.decodeIfPresent(Bool.self, forKey: .keepFullOnMultiview) ?? false
        omtQuality = try container.decodeIfPresent(OmtQuality.self, forKey: .omtQuality) ?? .default
        ndiQualityPolicy = try container.decodeIfPresent(NdiQualityPolicy.self, forKey: .ndiQualityPolicy) ?? .programPreview
        videoLoop = try container.decodeIfPresent(Bool.self, forKey: .videoLoop) ?? true
        videoPlayWhen = try container.decodeIfPresent(VideoPlayWhen.self, forKey: .videoPlayWhen) ?? .never
        videoRestartWhen = try container.decodeIfPresent(VideoTriggerWhen.self, forKey: .videoRestartWhen) ?? .never
        videoPauseWhen = try container.decodeIfPresent(VideoTriggerWhen.self, forKey: .videoPauseWhen) ?? .never
        guid = try container.decodeIfPresent(String.self, forKey: .guid) ?? UUID().uuidString
        captureWidth = try container.decodeIfPresent(UInt32.self, forKey: .captureWidth) ?? 0
        captureHeight = try container.decodeIfPresent(UInt32.self, forKey: .captureHeight) ?? 0
        captureFpsNum = try container.decodeIfPresent(UInt32.self, forKey: .captureFpsNum) ?? 0
        captureFpsDen = try container.decodeIfPresent(UInt32.self, forKey: .captureFpsDen) ?? 0
        desktopCursor = try container.decodeIfPresent(Bool.self, forKey: .desktopCursor) ?? true
        tags = try container.decodeIfPresent([String].self, forKey: .tags) ?? []
        mixSource = try container.decodeIfPresent(MixSource.self, forKey: .mixSource) ?? .muProgram
        mixTargetId = try container.decodeIfPresent(UInt64.self, forKey: .mixTargetId) ?? 0
        audioCaptureMode = try container.decodeIfPresent(AudioCaptureMode.self, forKey: .audioCaptureMode) ?? .mic
        audioDeviceKind = try container.decodeIfPresent(AudioDeviceKind.self, forKey: .audioDeviceKind) ?? .coreAudio
        audioDeviceId = try container.decodeIfPresent(String.self, forKey: .audioDeviceId) ?? ""
        audioMapLeft = try container.decodeIfPresent(Int32.self, forKey: .audioMapLeft) ?? 0
        audioMapRight = try container.decodeIfPresent(Int32.self, forKey: .audioMapRight) ?? 1
        audioProcessExe = try container.decodeIfPresent(String.self, forKey: .audioProcessExe) ?? ""
        audioProcessAumid = try container.decodeIfPresent(String.self, forKey: .audioProcessAumid) ?? ""
        decklinkMode = try container.decodeIfPresent(String.self, forKey: .decklinkMode) ?? ""
        if kind != .mix {
            mixSource = .muProgram
            mixTargetId = 0
        } else {
            audioUnits = []
        }
    }
}

enum CropEdit {
    case all, left, up, right, down
}

private func cropInsets(x: Float, y: Float, w: Float, h: Float) -> (Float, Float, Float, Float) {
    (x, y, 1 - x - w, 1 - y - h)
}

private func applyCropClamp(
    cropX: inout Float,
    cropY: inout Float,
    cropWidth: inout Float,
    cropHeight: inout Float,
    minX: Float,
    minY: Float,
    edit: CropEdit,
    value: Float? = nil
) {
    var (left, up, right, down) = cropInsets(x: cropX, y: cropY, w: cropWidth, h: cropHeight)
    if let value {
        switch edit {
        case .left: left = value
        case .up: up = value
        case .right: right = value
        case .down: down = value
        case .all: break
        }
    }
    left = max(0, left)
    up = max(0, up)
    right = max(0, right)
    down = max(0, down)
    switch edit {
    case .left:
        left = min(max(0, 1 - right), max(0, left))
    case .up:
        up = min(max(0, 1 - down), max(0, up))
    case .right:
        right = min(max(0, 1 - left), max(0, right))
    case .down:
        down = min(max(0, 1 - up), max(0, down))
    case .all:
        left = min(1, max(0, left))
        up = min(1, max(0, up))
        right = min(max(0, 1 - left), max(0, right))
        down = min(max(0, 1 - up), max(0, down))
    }
    cropX = left
    cropY = up
    cropWidth = max(minX, 1 - left - right)
    cropHeight = max(minY, 1 - up - down)
}

struct SceneLayer: Identifiable, Codable, Equatable, Hashable {
    var id = UUID()
    var inputId: UInt64
    var x: Float = 0
    var y: Float = 0
    var width: Float = 1
    var height: Float = 1
    var opacity: Float = 1
    var z: Int32 = 0
    var audioFollow: Bool = true
    var locked: Bool = false
    var hidden: Bool = false
    var sizeLinked: Bool = true
    var cropX: Float = 0
    var cropY: Float = 0
    var cropWidth: Float = 1
    var cropHeight: Float = 1
    var layerId: UInt64 = 0

    mutating func clampCrop(minX: Float = 0, minY: Float = 0, edit: CropEdit = .all) {
        applyCropClamp(
            cropX: &cropX,
            cropY: &cropY,
            cropWidth: &cropWidth,
            cropHeight: &cropHeight,
            minX: minX,
            minY: minY,
            edit: edit
        )
    }

    mutating func setCropInset(_ value: Float, edit: CropEdit) {
        applyCropClamp(
            cropX: &cropX,
            cropY: &cropY,
            cropWidth: &cropWidth,
            cropHeight: &cropHeight,
            minX: 0,
            minY: 0,
            edit: edit,
            value: value
        )
    }

    mutating func resetLayout() {
        x = 0
        y = 0
        width = 1
        height = 1
        sizeLinked = true
        resetLayoutExtras()
    }

    mutating func resetLayoutExtras() {
        opacity = 1
        cropX = 0
        cropY = 0
        cropWidth = 1
        cropHeight = 1
    }

    enum CodingKeys: String, CodingKey {
        case inputId, x, y, width, height, opacity, z, audioFollow, locked, hidden, sizeLinked, cropX, cropY, cropWidth, cropHeight, layerId
    }

    init(inputId: UInt64, x: Float = 0, y: Float = 0, width: Float = 1, height: Float = 1, opacity: Float = 1, z: Int32 = 0, audioFollow: Bool = true, locked: Bool = false, hidden: Bool = false, sizeLinked: Bool = true, cropX: Float = 0, cropY: Float = 0, cropWidth: Float = 1, cropHeight: Float = 1, layerId: UInt64 = 0) {
        self.id = UUID()
        self.inputId = inputId
        self.x = x
        self.y = y
        self.width = width
        self.height = height
        self.opacity = opacity
        self.z = z
        self.audioFollow = audioFollow
        self.locked = locked
        self.hidden = hidden
        self.sizeLinked = sizeLinked
        self.cropX = cropX
        self.cropY = cropY
        self.cropWidth = cropWidth
        self.cropHeight = cropHeight
        self.layerId = layerId
    }

    func encode(to encoder: Encoder) throws {
        var container = encoder.container(keyedBy: CodingKeys.self)
        try container.encode(inputId, forKey: .inputId)
        try container.encode(x, forKey: .x)
        try container.encode(y, forKey: .y)
        try container.encode(width, forKey: .width)
        try container.encode(height, forKey: .height)
        try container.encode(opacity, forKey: .opacity)
        try container.encode(z, forKey: .z)
        try container.encode(audioFollow, forKey: .audioFollow)
        try container.encode(locked, forKey: .locked)
        try container.encode(hidden, forKey: .hidden)
        try container.encode(sizeLinked, forKey: .sizeLinked)
        try container.encode(cropX, forKey: .cropX)
        try container.encode(cropY, forKey: .cropY)
        try container.encode(cropWidth, forKey: .cropWidth)
        try container.encode(cropHeight, forKey: .cropHeight)
        try container.encode(layerId, forKey: .layerId)
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        inputId = try container.decode(UInt64.self, forKey: .inputId)
        x = try container.decodeIfPresent(Float.self, forKey: .x) ?? 0
        y = try container.decodeIfPresent(Float.self, forKey: .y) ?? 0
        width = try container.decodeIfPresent(Float.self, forKey: .width) ?? 1
        height = try container.decodeIfPresent(Float.self, forKey: .height) ?? 1
        opacity = try container.decodeIfPresent(Float.self, forKey: .opacity) ?? 1
        z = try container.decodeIfPresent(Int32.self, forKey: .z) ?? 0
        audioFollow = try container.decodeIfPresent(Bool.self, forKey: .audioFollow) ?? true
        locked = try container.decodeIfPresent(Bool.self, forKey: .locked) ?? false
        hidden = try container.decodeIfPresent(Bool.self, forKey: .hidden) ?? false
        sizeLinked = try container.decodeIfPresent(Bool.self, forKey: .sizeLinked) ?? true
        cropX = try container.decodeIfPresent(Float.self, forKey: .cropX) ?? 0
        cropY = try container.decodeIfPresent(Float.self, forKey: .cropY) ?? 0
        cropWidth = try container.decodeIfPresent(Float.self, forKey: .cropWidth) ?? 1
        cropHeight = try container.decodeIfPresent(Float.self, forKey: .cropHeight) ?? 1
        layerId = try container.decodeIfPresent(UInt64.self, forKey: .layerId) ?? 0
    }
}

struct BezierHandles: Codable, Equatable, Hashable {
    var x1: Float = 0
    var y1: Float = 0
    var x2: Float = 1
    var y2: Float = 1
}

struct SceneLayerGeom: Codable, Equatable, Hashable {
    var x: Float = 0
    var y: Float = 0
    var width: Float = 1
    var height: Float = 1
    var opacity: Float = 1
    var z: Int32 = 0
    var cropX: Float = 0
    var cropY: Float = 0
    var cropWidth: Float = 1
    var cropHeight: Float = 1

    static func from(_ layer: SceneLayer) -> SceneLayerGeom {
        SceneLayerGeom(
            x: layer.x, y: layer.y, width: layer.width, height: layer.height, opacity: layer.opacity, z: layer.z,
            cropX: layer.cropX, cropY: layer.cropY, cropWidth: layer.cropWidth, cropHeight: layer.cropHeight
        )
    }
}

struct LayerKey: Codable, Equatable, Hashable {
    var layerId: UInt64 = 0
    var geom: SceneLayerGeom = SceneLayerGeom()
}

struct Motion: Codable, Equatable, Hashable {
    var durationFrames: UInt32 = 15
    var easing: UInt32 = 0
    var bezier: BezierHandles?
}

struct SceneCamera: Codable, Equatable, Hashable {
    var x: Float = 0.5
    var y: Float = 0.5
    var zoom: Float = 1

    static let identity = SceneCamera()

    func clamped() -> SceneCamera {
        let zoom = min(8, max(1, zoom))
        let margin = 0.5 / zoom
        return SceneCamera(
            x: min(1 - margin, max(margin, x)),
            y: min(1 - margin, max(margin, y)),
            zoom: zoom
        )
    }
}

struct SceneState: Identifiable, Codable, Equatable, Hashable {
    var id: UInt64
    var name: String = ""
    var layers: [LayerKey] = []
    var camera: SceneCamera?
    var enter: Motion = Motion()
}

struct SequenceStep: Codable, Equatable, Hashable {
    var stateId: UInt64 = 0
    var motion: Motion?
    var holdFrames: UInt32 = 0
    /// Replay cue this step fires. Kept in the session document, so a Windows or
    /// core edit survives a save here.
    var replay: SequenceReplayAction?
}

/// What an animation step does to Replay.
struct SequenceReplayAction: Codable, Equatable, Hashable {
    var channel: UInt32 = 0
    /// Empty means the newest clip on the channel.
    var clipUid: String = ""
    var play: Bool = false
}

struct SceneSequence: Identifiable, Codable, Equatable, Hashable {
    var id: UInt64
    var name: String = ""
    var steps: [SequenceStep] = []
}

/// What a scene's animation is doing right now. Playback is live-only.
struct SceneAnimLive: Equatable {
    var shownState: UInt64?
    var movingState: UInt64?
    var sequenceId: UInt64?
    var stepIndex: Int
    var holding: Bool

    static let idle = SceneAnimLive(shownState: nil, movingState: nil, sequenceId: nil, stepIndex: -1, holding: false)

    var litState: UInt64? { movingState ?? shownState }

    static func sameState(_ ids: [UInt64]) -> UInt64? {
        guard let first = ids.first, ids.allSatisfy({ $0 == first }) else { return nil }
        return first
    }

    /// A state lights only once its camera has arrived too, when it carries one.
    static func shown(_ ids: [UInt64], cameraState: UInt64, states: [SceneState]) -> UInt64? {
        var agreed = sameState(ids)
        if agreed == nil && ids.isEmpty && cameraState != 0 {
            agreed = cameraState
        }
        if let id = agreed, states.first(where: { $0.id == id })?.camera != nil, cameraState != id {
            return nil
        }
        return agreed
    }
}

struct SceneEntry: Identifiable, Codable {
    var id: UInt64
    var guid: String = UUID().uuidString
    var name: String
    var monitorId: UInt64 = 0
    var layers: [SceneLayer] = []
    var states: [SceneState] = []
    var sequences: [SceneSequence] = []
    var tags: [String] = []
    var previewCollapsed: Bool = false
    var camera: SceneCamera = .identity
    var gpuId: UInt64 { EIVIZ_SCENE_BASE | id }

    enum CodingKeys: String, CodingKey {
        case id, guid, name, layers, tags, previewCollapsed, states, sequences, camera
    }

    init(
        id: UInt64,
        guid: String = UUID().uuidString,
        name: String,
        monitorId: UInt64 = 0,
        layers: [SceneLayer] = [],
        tags: [String] = [],
        previewCollapsed: Bool = false
    ) {
        self.id = id
        self.guid = guid
        self.name = name
        self.monitorId = monitorId
        self.layers = layers
        self.tags = tags
        self.previewCollapsed = previewCollapsed
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        id = try container.decode(UInt64.self, forKey: .id)
        guid = try container.decodeIfPresent(String.self, forKey: .guid) ?? UUID().uuidString
        name = try container.decode(String.self, forKey: .name)
        layers = try container.decodeIfPresent([SceneLayer].self, forKey: .layers) ?? []
        states = try container.decodeIfPresent([SceneState].self, forKey: .states) ?? []
        sequences = try container.decodeIfPresent([SceneSequence].self, forKey: .sequences) ?? []
        tags = try container.decodeIfPresent([String].self, forKey: .tags) ?? []
        previewCollapsed = try container.decodeIfPresent(Bool.self, forKey: .previewCollapsed) ?? false
        camera = try container.decodeIfPresent(SceneCamera.self, forKey: .camera) ?? .identity
    }

    func encode(to encoder: Encoder) throws {
        var container = encoder.container(keyedBy: CodingKeys.self)
        try container.encode(id, forKey: .id)
        try container.encode(guid, forKey: .guid)
        try container.encode(name, forKey: .name)
        try container.encode(layers, forKey: .layers)
        try container.encode(states, forKey: .states)
        try container.encode(sequences, forKey: .sequences)
        try container.encode(tags, forKey: .tags)
        try container.encode(previewCollapsed, forKey: .previewCollapsed)
        try container.encode(camera, forKey: .camera)
    }

    mutating func assignLayerIds() {
        var next = layers.map(\.layerId).max() ?? 0
        var seen = Set<UInt64>()
        for index in layers.indices {
            let id = layers[index].layerId
            if id == 0 || seen.contains(id) {
                next += 1
                layers[index].layerId = next
            }
            seen.insert(layers[index].layerId)
        }
    }
}

struct SceneLayoutPreset: Identifiable, Codable {
    var id = UUID()
    var name: String
    var layers: [SceneLayer]

    enum CodingKeys: String, CodingKey {
        case name, layers
    }
}

struct TransitionPreset: Identifiable, Codable {
    var id = UUID()
    var kind: UInt32 = EIVIZ_TRANSITION_FADE
    var durationValue: UInt32 = 30
    var durationUnit: UInt32 = 0
    var swap: Bool = true
    var keepPreview: Bool = true
    var easing: UInt32 = 0
    var bezier: BezierHandles?
    var direction: UInt32 = 0
    var dipR: Float = 0
    var dipG: Float = 0
    var dipB: Float = 0
    var dipA: Float = 1
    var softness: Float = 0.02
    var param: Float = 0
    var customWgsl: String?
    var durationLabel: String { "\(durationValue)\(durationUnit == EIVIZ_DURATION_MS ? "ms" : "f")" }
    var hasDuration: Bool { kind != EIVIZ_TRANSITION_CUT }
    var hasEasing: Bool { hasDuration }
    var hasDirection: Bool { TransitionCatalog.info(kind).hasDirection }
    var hasDipColor: Bool { TransitionCatalog.info(kind).hasDipColor }
    var hasSoftness: Bool { TransitionCatalog.showsSoftness(kind) }
    var hasParam: Bool { TransitionCatalog.info(kind).hasParam }
    var hasCustomWgsl: Bool { kind == EIVIZ_TRANSITION_CUSTOM }
    var label: String { TransitionCatalog.label(kind) }

    enum CodingKeys: String, CodingKey {
        case kind, durationValue, durationUnit, swap, keepPreview, easing, bezier, direction, dipR, dipG, dipB, dipA, softness, param, customWgsl
    }

    init(
        kind: UInt32 = EIVIZ_TRANSITION_FADE,
        durationValue: UInt32 = 30,
        durationUnit: UInt32 = 0,
        swap: Bool = true,
        keepPreview: Bool = true,
        easing: UInt32 = 0,
        direction: UInt32 = 0,
        dipR: Float = 0,
        dipG: Float = 0,
        dipB: Float = 0,
        dipA: Float = 1,
        softness: Float = 0.02,
        param: Float = 0,
        customWgsl: String? = nil
    ) {
        self.kind = kind
        self.durationValue = durationValue
        self.durationUnit = durationUnit
        self.swap = swap
        self.keepPreview = keepPreview
        self.easing = easing
        self.direction = direction
        self.dipR = dipR
        self.dipG = dipG
        self.dipB = dipB
        self.dipA = dipA
        self.softness = softness
        self.param = param
        self.customWgsl = customWgsl
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        kind = try container.decodeIfPresent(UInt32.self, forKey: .kind) ?? EIVIZ_TRANSITION_FADE
        durationValue = try container.decodeIfPresent(UInt32.self, forKey: .durationValue) ?? 30
        durationUnit = try container.decodeIfPresent(UInt32.self, forKey: .durationUnit) ?? 0
        swap = try container.decodeIfPresent(Bool.self, forKey: .swap) ?? true
        keepPreview = try container.decodeIfPresent(Bool.self, forKey: .keepPreview) ?? true
        easing = try container.decodeIfPresent(UInt32.self, forKey: .easing) ?? 0
        bezier = try container.decodeIfPresent(BezierHandles.self, forKey: .bezier)
        direction = try container.decodeIfPresent(UInt32.self, forKey: .direction) ?? 0
        dipR = try container.decodeIfPresent(Float.self, forKey: .dipR) ?? 0
        dipG = try container.decodeIfPresent(Float.self, forKey: .dipG) ?? 0
        dipB = try container.decodeIfPresent(Float.self, forKey: .dipB) ?? 0
        dipA = try container.decodeIfPresent(Float.self, forKey: .dipA) ?? 1
        softness = try container.decodeIfPresent(Float.self, forKey: .softness) ?? 0.02
        param = try container.decodeIfPresent(Float.self, forKey: .param) ?? 0
        customWgsl = try container.decodeIfPresent(String.self, forKey: .customWgsl)
    }

    func encode(to encoder: Encoder) throws {
        var container = encoder.container(keyedBy: CodingKeys.self)
        try container.encode(kind, forKey: .kind)
        try container.encode(durationValue, forKey: .durationValue)
        try container.encode(durationUnit, forKey: .durationUnit)
        try container.encode(swap, forKey: .swap)
        try container.encode(keepPreview, forKey: .keepPreview)
        try container.encode(easing, forKey: .easing)
        try container.encodeIfPresent(bezier, forKey: .bezier)
        try container.encode(direction, forKey: .direction)
        try container.encode(dipR, forKey: .dipR)
        try container.encode(dipG, forKey: .dipG)
        try container.encode(dipB, forKey: .dipB)
        try container.encode(dipA, forKey: .dipA)
        try container.encode(softness, forKey: .softness)
        try container.encode(param, forKey: .param)
        try container.encodeIfPresent(customWgsl, forKey: .customWgsl)
    }
}

enum OverlaySourceKind: UInt32, Codable {
    case scene = 0
    case input = 1
}

struct OverlaySlot: Identifiable, Codable, Equatable, Hashable {
    var id: UInt64 = 0
    var sourceKind: OverlaySourceKind = .scene
    var sceneGpuId: UInt64 = 0
    var x: Float = 0.62
    var y: Float = 0.08
    var width: Float = 0.32
    var height: Float = 0.32
    var opacity: Float = 1
    var z: Int32 = 0
    var transitionKind: UInt32 = EIVIZ_TRANSITION_FADE
    var durationValue: UInt32 = 15
    var durationUnit: UInt32 = 0
    var easing: UInt32 = 0
    var bezier: BezierHandles?
    var audioFollow: Bool = true
    var locked: Bool = false
    var hidden: Bool = false
    var sizeLinked: Bool = true
    var cropX: Float = 0
    var cropY: Float = 0
    var cropWidth: Float = 1
    var cropHeight: Float = 1

    mutating func clampCrop(minX: Float = 0, minY: Float = 0, edit: CropEdit = .all) {
        applyCropClamp(
            cropX: &cropX,
            cropY: &cropY,
            cropWidth: &cropWidth,
            cropHeight: &cropHeight,
            minX: minX,
            minY: minY,
            edit: edit
        )
    }

    mutating func setCropInset(_ value: Float, edit: CropEdit) {
        applyCropClamp(
            cropX: &cropX,
            cropY: &cropY,
            cropWidth: &cropWidth,
            cropHeight: &cropHeight,
            minX: 0,
            minY: 0,
            edit: edit,
            value: value
        )
    }

    mutating func resetLayout() {
        x = 0.62
        y = 0.08
        width = 0.32
        height = 0.32
        sizeLinked = true
        opacity = 1
        cropX = 0
        cropY = 0
        cropWidth = 1
        cropHeight = 1
    }

    enum CodingKeys: String, CodingKey {
        case id, sourceKind, sceneGpuId, x, y, width, height, opacity, z, transitionKind, durationValue, durationUnit, easing, bezier, audioFollow, locked, hidden, sizeLinked, cropX, cropY, cropWidth, cropHeight
    }

    init(id: UInt64 = 0, sourceKind: OverlaySourceKind = .scene, sceneGpuId: UInt64 = 0) {
        self.id = id
        self.sourceKind = sourceKind
        self.sceneGpuId = sceneGpuId
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        id = try container.decodeIfPresent(UInt64.self, forKey: .id) ?? 0
        sourceKind = try container.decodeIfPresent(OverlaySourceKind.self, forKey: .sourceKind) ?? .scene
        sceneGpuId = try container.decodeIfPresent(UInt64.self, forKey: .sceneGpuId) ?? 0
        x = try container.decodeIfPresent(Float.self, forKey: .x) ?? 0.62
        y = try container.decodeIfPresent(Float.self, forKey: .y) ?? 0.08
        width = try container.decodeIfPresent(Float.self, forKey: .width) ?? 0.32
        height = try container.decodeIfPresent(Float.self, forKey: .height) ?? 0.32
        opacity = try container.decodeIfPresent(Float.self, forKey: .opacity) ?? 1
        z = try container.decodeIfPresent(Int32.self, forKey: .z) ?? 0
        transitionKind = try container.decodeIfPresent(UInt32.self, forKey: .transitionKind) ?? EIVIZ_TRANSITION_FADE
        durationValue = try container.decodeIfPresent(UInt32.self, forKey: .durationValue) ?? 15
        durationUnit = try container.decodeIfPresent(UInt32.self, forKey: .durationUnit) ?? 0
        easing = try container.decodeIfPresent(UInt32.self, forKey: .easing) ?? 0
        bezier = try container.decodeIfPresent(BezierHandles.self, forKey: .bezier)
        audioFollow = try container.decodeIfPresent(Bool.self, forKey: .audioFollow) ?? true
        locked = try container.decodeIfPresent(Bool.self, forKey: .locked) ?? false
        hidden = try container.decodeIfPresent(Bool.self, forKey: .hidden) ?? false
        sizeLinked = try container.decodeIfPresent(Bool.self, forKey: .sizeLinked) ?? true
        cropX = try container.decodeIfPresent(Float.self, forKey: .cropX) ?? 0
        cropY = try container.decodeIfPresent(Float.self, forKey: .cropY) ?? 0
        cropWidth = try container.decodeIfPresent(Float.self, forKey: .cropWidth) ?? 1
        cropHeight = try container.decodeIfPresent(Float.self, forKey: .cropHeight) ?? 1
    }

    func encode(to encoder: Encoder) throws {
        var container = encoder.container(keyedBy: CodingKeys.self)
        try container.encode(id, forKey: .id)
        try container.encode(sourceKind, forKey: .sourceKind)
        try container.encode(sceneGpuId, forKey: .sceneGpuId)
        try container.encode(x, forKey: .x)
        try container.encode(y, forKey: .y)
        try container.encode(width, forKey: .width)
        try container.encode(height, forKey: .height)
        try container.encode(opacity, forKey: .opacity)
        try container.encode(z, forKey: .z)
        try container.encode(transitionKind, forKey: .transitionKind)
        try container.encode(durationValue, forKey: .durationValue)
        try container.encode(durationUnit, forKey: .durationUnit)
        try container.encode(easing, forKey: .easing)
        try container.encodeIfPresent(bezier, forKey: .bezier)
        try container.encode(audioFollow, forKey: .audioFollow)
        try container.encode(locked, forKey: .locked)
        try container.encode(hidden, forKey: .hidden)
        try container.encode(sizeLinked, forKey: .sizeLinked)
        try container.encode(cropX, forKey: .cropX)
        try container.encode(cropY, forKey: .cropY)
        try container.encode(cropWidth, forKey: .cropWidth)
        try container.encode(cropHeight, forKey: .cropHeight)
    }
}

struct MixingUnitEntry: Identifiable, Codable {
    var id: UInt64
    var name: String
    var width: UInt32 = 1920
    var height: UInt32 = 1080
    var fpsNum: UInt32 = 60_000
    var fpsDen: UInt32 = 1_001
    var overlaysOnAir: [UInt64] = []
    var audio: MuAudio = MuAudio()
    var audioLink: AudioLinkMode = .follow
    var alwaysOnTop: Bool = true
    var previewSceneId: UInt64 = 0
    var programSceneId: UInt64 = 0
    var switcherSceneFilter: SwitcherSceneFilter = .all
    var switcherSceneIds: [UInt64] = []
    var displayName: String { "\(name)  \(width)x\(height) \(fpsLabel)" }

    func showsOnSwitcher(_ scene: SceneEntry) -> Bool {
        switch switcherSceneFilter {
        case .all: return true
        case .include: return switcherSceneIds.contains(scene.id)
        case .exclude: return !switcherSceneIds.contains(scene.id)
        }
    }
    var fpsLabel: String {
        if fpsNum == 24_000 && fpsDen == 1_001 { return "23.976p" }
        if fpsNum == 30_000 && fpsDen == 1_001 { return "29.97p" }
        if fpsNum == 60_000 && fpsDen == 1_001 { return "59.94p" }
        if fpsNum == 120_000 && fpsDen == 1_001 { return "119.88p" }
        if fpsDen == 1 { return "\(fpsNum)p" }
        return "\(fpsNum)/\(fpsDen)"
    }
    func durationMs(_ frames: UInt32) -> UInt32 {
        UInt32(max(1, (Double(frames) * 1000.0 * Double(fpsDen) / Double(fpsNum)).rounded()))
    }

    func durationMs(for preset: TransitionPreset) -> UInt32 {
        preset.durationUnit == 1 ? max(1, preset.durationValue) : durationMs(preset.durationValue)
    }

    init(id: UInt64, name: String) {
        self.id = id
        self.name = name
    }

    enum CodingKeys: String, CodingKey {
        case id, name, width, height, fpsNum, fpsDen, overlaysOnAir, audio, audioLink, alwaysOnTop
        case previewSceneId, programSceneId
        case switcherSceneFilter, switcherSceneIds
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        id = try container.decode(UInt64.self, forKey: .id)
        name = try container.decode(String.self, forKey: .name)
        width = try container.decodeIfPresent(UInt32.self, forKey: .width) ?? 1920
        height = try container.decodeIfPresent(UInt32.self, forKey: .height) ?? 1080
        fpsNum = try container.decodeIfPresent(UInt32.self, forKey: .fpsNum) ?? 60_000
        fpsDen = try container.decodeIfPresent(UInt32.self, forKey: .fpsDen) ?? 1_001
        overlaysOnAir = try container.decodeIfPresent([UInt64].self, forKey: .overlaysOnAir) ?? []
        audio = try container.decodeIfPresent(MuAudio.self, forKey: .audio) ?? MuAudio()
        audioLink = try container.decodeIfPresent(AudioLinkMode.self, forKey: .audioLink) ?? .follow
        alwaysOnTop = try container.decodeIfPresent(Bool.self, forKey: .alwaysOnTop) ?? true
        previewSceneId = try container.decodeIfPresent(UInt64.self, forKey: .previewSceneId) ?? 0
        programSceneId = try container.decodeIfPresent(UInt64.self, forKey: .programSceneId) ?? 0
        switcherSceneFilter = try container.decodeIfPresent(SwitcherSceneFilter.self, forKey: .switcherSceneFilter) ?? .all
        switcherSceneIds = try container.decodeIfPresent([UInt64].self, forKey: .switcherSceneIds) ?? []
    }
}

enum SwitcherSceneFilter: String, Codable {
    case all = "All"
    case include = "Include"
    case exclude = "Exclude"
}

struct OutputEntry: Identifiable, Codable {
    var id: UInt64
    var name: String
    var transport: OutputTransport = .omt
    var sourceKind: OutputSourceKind = .muProgram
    var sourceId: UInt64 = 0
    var unitId: UInt64 = 1
    var useGpu: Bool = false
    var enabled: Bool = true
    var audioUnitId: UInt64 = 0
    var skipEncodeWhenNoReceivers: Bool = true
    var width: UInt32 = 0
    var height: UInt32 = 0
    var fpsNum: UInt32 = 0
    var fpsDen: UInt32 = 0
    var decklinkDevice: String = ""
    var decklinkMode: String = ""
    var decklinkExternalKey: Bool = false
    var rtmpUrl: String = ""
    var rtmpSecretRef: String = ""
    var streamEncoderId: UInt64 = 0

    enum CodingKeys: String, CodingKey {
        case id, name, transport, sourceKind, sourceId, unitId, useGpu, enabled, audioUnitId
        case skipEncodeWhenNoReceivers, width, height, fpsNum, fpsDen
        case decklinkDevice, decklinkMode, decklinkExternalKey
        case rtmpUrl, rtmpSecretRef, streamEncoderId
    }

    init(
        id: UInt64,
        name: String,
        transport: OutputTransport = .omt,
        sourceKind: OutputSourceKind = .muProgram,
        sourceId: UInt64 = 0,
        unitId: UInt64 = 1,
        useGpu: Bool = false,
        enabled: Bool = true,
        audioUnitId: UInt64 = 0,
        skipEncodeWhenNoReceivers: Bool = true,
        width: UInt32 = 0,
        height: UInt32 = 0,
        fpsNum: UInt32 = 0,
        fpsDen: UInt32 = 0,
        decklinkDevice: String = "",
        decklinkMode: String = "",
        decklinkExternalKey: Bool = false,
        rtmpUrl: String = "",
        rtmpSecretRef: String = "",
        streamEncoderId: UInt64 = 0
    ) {
        self.id = id
        self.name = name
        self.transport = transport
        self.sourceKind = sourceKind
        self.sourceId = sourceId
        self.unitId = unitId
        self.useGpu = useGpu
        self.enabled = enabled
        self.audioUnitId = audioUnitId
        self.skipEncodeWhenNoReceivers = skipEncodeWhenNoReceivers
        self.width = width
        self.height = height
        self.fpsNum = fpsNum
        self.fpsDen = fpsDen
        self.decklinkDevice = decklinkDevice
        self.decklinkMode = decklinkMode
        self.decklinkExternalKey = decklinkExternalKey
        self.rtmpUrl = rtmpUrl
        self.rtmpSecretRef = rtmpSecretRef
        self.streamEncoderId = streamEncoderId
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        id = try container.decode(UInt64.self, forKey: .id)
        name = try container.decode(String.self, forKey: .name)
        transport = try container.decodeIfPresent(OutputTransport.self, forKey: .transport) ?? .omt
        sourceKind = try container.decodeIfPresent(OutputSourceKind.self, forKey: .sourceKind) ?? .muProgram
        sourceId = try container.decodeIfPresent(UInt64.self, forKey: .sourceId) ?? 0
        unitId = try container.decodeIfPresent(UInt64.self, forKey: .unitId) ?? 1
        useGpu = try container.decodeIfPresent(Bool.self, forKey: .useGpu) ?? false
        enabled = try container.decodeIfPresent(Bool.self, forKey: .enabled) ?? true
        audioUnitId = try container.decodeIfPresent(UInt64.self, forKey: .audioUnitId) ?? 0
        skipEncodeWhenNoReceivers = try container.decodeIfPresent(Bool.self, forKey: .skipEncodeWhenNoReceivers) ?? true
        width = try container.decodeIfPresent(UInt32.self, forKey: .width) ?? 0
        height = try container.decodeIfPresent(UInt32.self, forKey: .height) ?? 0
        fpsNum = try container.decodeIfPresent(UInt32.self, forKey: .fpsNum) ?? 0
        fpsDen = try container.decodeIfPresent(UInt32.self, forKey: .fpsDen) ?? 0
        decklinkDevice = try container.decodeIfPresent(String.self, forKey: .decklinkDevice) ?? ""
        decklinkMode = try container.decodeIfPresent(String.self, forKey: .decklinkMode) ?? ""
        decklinkExternalKey = try container.decodeIfPresent(Bool.self, forKey: .decklinkExternalKey) ?? false
        rtmpUrl = try container.decodeIfPresent(String.self, forKey: .rtmpUrl) ?? ""
        rtmpSecretRef = try container.decodeIfPresent(String.self, forKey: .rtmpSecretRef) ?? ""
        streamEncoderId = try container.decodeIfPresent(UInt64.self, forKey: .streamEncoderId) ?? 0
    }
}

struct StreamEncoderEntry: Identifiable {
    var id: UInt64
    var name: String = ""
    var sourceKind: OutputSourceKind = .muProgram
    var sourceId: UInt64 = 0
    var unitId: UInt64 = 1
    var audioUnitId: UInt64 = 1
    var width: UInt32 = 1920
    var height: UInt32 = 1080
    var fpsNum: UInt32 = 60_000
    var fpsDen: UInt32 = 1_001
    var videoBitrate: UInt32 = 6_000_000
    var audioBitrate: UInt32 = 128_000
    var keyint: UInt32 = 120
    var videoOnly: Bool = false
    var encoderThreads: UInt32 = 0
    /// Milliseconds to hold before the first send. Zero sends immediately.
    var bufferMs: UInt32 = 0
    var encoder: String = "VideoToolbox"
    /// Encoder device the operator picked, by the name the mixer reports.
    /// Empty uses the mixer's own order.
    var encoderDevice: String = ""
    var complexity: UInt32 = 0
    var refFrames: UInt32 = 1
    var cabac: Bool = false
    var deblock: Bool = true
    var backgroundDetection: Bool = true
    var adaptiveQuant: Bool = false
    var sceneChange: Bool = false
    /// Added on top of the measured video encode time.
    var audioDelayMs: UInt32 = 0
    /// Folded in Settings > Streaming.
    var collapsed: Bool = false
}

extension StreamEncoderEntry: Codable {
    enum CodingKeys: String, CodingKey {
        case id, name, sourceKind, sourceId, unitId, audioUnitId
        case width, height, fpsNum, fpsDen
        case videoBitrate, audioBitrate, keyint, videoOnly, encoderThreads, bufferMs
        case encoder, encoderDevice, complexity, refFrames, cabac, deblock
        case backgroundDetection, adaptiveQuant, sceneChange, audioDelayMs, collapsed
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        id = try container.decode(UInt64.self, forKey: .id)
        name = try container.decodeIfPresent(String.self, forKey: .name) ?? ""
        sourceKind = try container.decodeIfPresent(OutputSourceKind.self, forKey: .sourceKind) ?? .muProgram
        sourceId = try container.decodeIfPresent(UInt64.self, forKey: .sourceId) ?? 0
        unitId = try container.decodeIfPresent(UInt64.self, forKey: .unitId) ?? 1
        audioUnitId = try container.decodeIfPresent(UInt64.self, forKey: .audioUnitId) ?? 1
        width = try container.decodeIfPresent(UInt32.self, forKey: .width) ?? 1920
        height = try container.decodeIfPresent(UInt32.self, forKey: .height) ?? 1080
        fpsNum = try container.decodeIfPresent(UInt32.self, forKey: .fpsNum) ?? 60_000
        fpsDen = try container.decodeIfPresent(UInt32.self, forKey: .fpsDen) ?? 1_001
        videoBitrate = try container.decodeIfPresent(UInt32.self, forKey: .videoBitrate) ?? 6_000_000
        audioBitrate = try container.decodeIfPresent(UInt32.self, forKey: .audioBitrate) ?? 128_000
        keyint = try container.decodeIfPresent(UInt32.self, forKey: .keyint) ?? 120
        videoOnly = try container.decodeIfPresent(Bool.self, forKey: .videoOnly) ?? false
        encoderThreads = try container.decodeIfPresent(UInt32.self, forKey: .encoderThreads) ?? 0
        bufferMs = try container.decodeIfPresent(UInt32.self, forKey: .bufferMs) ?? 0
        encoder = try container.decodeIfPresent(String.self, forKey: .encoder) ?? "OpenH264"
        encoderDevice = try container.decodeIfPresent(String.self, forKey: .encoderDevice) ?? ""
        complexity = try container.decodeIfPresent(UInt32.self, forKey: .complexity) ?? 0
        refFrames = try container.decodeIfPresent(UInt32.self, forKey: .refFrames) ?? 1
        cabac = try container.decodeIfPresent(Bool.self, forKey: .cabac) ?? false
        deblock = try container.decodeIfPresent(Bool.self, forKey: .deblock) ?? true
        backgroundDetection = try container.decodeIfPresent(Bool.self, forKey: .backgroundDetection) ?? true
        adaptiveQuant = try container.decodeIfPresent(Bool.self, forKey: .adaptiveQuant) ?? false
        sceneChange = try container.decodeIfPresent(Bool.self, forKey: .sceneChange) ?? false
        audioDelayMs = try container.decodeIfPresent(UInt32.self, forKey: .audioDelayMs) ?? 0
        collapsed = try container.decodeIfPresent(Bool.self, forKey: .collapsed) ?? false
    }

    func encode(to encoder: Encoder) throws {
        var container = encoder.container(keyedBy: CodingKeys.self)
        try container.encode(id, forKey: .id)
        try container.encode(name, forKey: .name)
        try container.encode(sourceKind, forKey: .sourceKind)
        try container.encode(sourceId, forKey: .sourceId)
        try container.encode(unitId, forKey: .unitId)
        try container.encode(audioUnitId, forKey: .audioUnitId)
        try container.encode(width, forKey: .width)
        try container.encode(height, forKey: .height)
        try container.encode(fpsNum, forKey: .fpsNum)
        try container.encode(fpsDen, forKey: .fpsDen)
        try container.encode(videoBitrate, forKey: .videoBitrate)
        try container.encode(audioBitrate, forKey: .audioBitrate)
        try container.encode(keyint, forKey: .keyint)
        try container.encode(videoOnly, forKey: .videoOnly)
        try container.encode(encoderThreads, forKey: .encoderThreads)
        try container.encode(bufferMs, forKey: .bufferMs)
        try container.encode(self.encoder, forKey: .encoder)
        try container.encode(self.encoderDevice, forKey: .encoderDevice)
        try container.encode(complexity, forKey: .complexity)
        try container.encode(refFrames, forKey: .refFrames)
        try container.encode(cabac, forKey: .cabac)
        try container.encode(deblock, forKey: .deblock)
        try container.encode(backgroundDetection, forKey: .backgroundDetection)
        try container.encode(adaptiveQuant, forKey: .adaptiveQuant)
        try container.encode(sceneChange, forKey: .sceneChange)
        try container.encode(audioDelayMs, forKey: .audioDelayMs)
        try container.encode(collapsed, forKey: .collapsed)
    }
}

enum MultiviewTemplate: String, Codable, CaseIterable, Identifiable {
    case previewProgram8 = "PreviewProgram8"
    case previewProgram8Bottom = "PreviewProgram8Bottom"
    case previewProgram8Left = "PreviewProgram8Left"
    case previewProgram8Right = "PreviewProgram8Right"
    case previewProgram2 = "PreviewProgram2"
    case quad4TopLeft = "Quad4TopLeft"
    case quad4TopRight = "Quad4TopRight"
    case quad4BottomLeft = "Quad4BottomLeft"
    case quad4BottomRight = "Quad4BottomRight"
    case large5TopLeft = "Large5TopLeft"
    case large5TopRight = "Large5TopRight"
    case large5BottomLeft = "Large5BottomLeft"
    case large5BottomRight = "Large5BottomRight"
    case grid2x2 = "Grid2x2"
    case grid3x3 = "Grid3x3"
    case grid4x4 = "Grid4x4"

    var id: String { rawValue }

    static let groups: [(title: String, items: [MultiviewTemplate])] = [
        ("Preview + Program + 8", [.previewProgram8, .previewProgram8Bottom, .previewProgram8Left, .previewProgram8Right]),
        ("Preview + Program + 2", [.previewProgram2]),
        ("1 + 5", [.large5TopLeft, .large5TopRight, .large5BottomLeft, .large5BottomRight]),
        ("3 + 4", [.quad4TopLeft, .quad4TopRight, .quad4BottomLeft, .quad4BottomRight]),
        ("Grid", [.grid2x2, .grid3x3, .grid4x4])
    ]

    static var choices: [MultiviewTemplate] { groups.flatMap(\.items) }

    var title: String {
        switch self {
        case .previewProgram8: return "Buses on top"
        case .previewProgram8Bottom: return "Buses on bottom"
        case .previewProgram8Left: return "Buses on left"
        case .previewProgram8Right: return "Buses on right"
        case .previewProgram2: return "Buses on top"
        case .large5TopLeft: return "Large top-left"
        case .large5TopRight: return "Large top-right"
        case .large5BottomLeft: return "Large bottom-left"
        case .large5BottomRight: return "Large bottom-right"
        case .quad4TopLeft: return "Four top-left"
        case .quad4TopRight: return "Four top-right"
        case .quad4BottomLeft: return "Four bottom-left"
        case .quad4BottomRight: return "Four bottom-right"
        case .grid2x2: return "2×2"
        case .grid3x3: return "3×3"
        case .grid4x4: return "4×4"
        default: return rawValue
        }
    }

    var tileCount: Int {
        switch self {
        case .previewProgram2, .grid2x2: return 4
        case .quad4TopLeft, .quad4TopRight, .quad4BottomLeft, .quad4BottomRight: return 7
        case .large5TopLeft, .large5TopRight, .large5BottomLeft, .large5BottomRight: return 6
        case .grid3x3: return 9
        case .grid4x4: return 16
        default: return 10
        }
    }

    var panes: [MultiviewPane] {
        switch self {
        case .previewProgram2:
            return [
                MultiviewPane(x: 0, y: 0, width: 0.5, height: 0.5),
                MultiviewPane(x: 0.5, y: 0, width: 0.5, height: 0.5)
            ] + MultiviewPane.grid(cols: 2, rows: 1, x: 0, y: 0.5, width: 1, height: 0.5)
        case .previewProgram8:
            return [
                MultiviewPane(x: 0, y: 0, width: 0.5, height: 0.5),
                MultiviewPane(x: 0.5, y: 0, width: 0.5, height: 0.5)
            ] + MultiviewPane.grid(cols: 4, rows: 2, x: 0, y: 0.5, width: 1, height: 0.5)
        case .previewProgram8Bottom:
            return MultiviewPane.grid(cols: 4, rows: 2, x: 0, y: 0, width: 1, height: 0.5) + [
                MultiviewPane(x: 0, y: 0.5, width: 0.5, height: 0.5),
                MultiviewPane(x: 0.5, y: 0.5, width: 0.5, height: 0.5)
            ]
        case .previewProgram8Left:
            return [
                MultiviewPane(x: 0, y: 0.5, width: 0.5, height: 0.5),
                MultiviewPane(x: 0, y: 0, width: 0.5, height: 0.5)
            ] + MultiviewPane.grid(cols: 2, rows: 4, x: 0.5, y: 0, width: 0.5, height: 1)
        case .previewProgram8Right:
            return MultiviewPane.grid(cols: 2, rows: 4, x: 0, y: 0, width: 0.5, height: 1) + [
                MultiviewPane(x: 0.5, y: 0.5, width: 0.5, height: 0.5),
                MultiviewPane(x: 0.5, y: 0, width: 0.5, height: 0.5)
            ]
        case .quad4TopLeft: return MultiviewPane.quad4(smallQuad: 0)
        case .quad4TopRight: return MultiviewPane.quad4(smallQuad: 1)
        case .quad4BottomLeft: return MultiviewPane.quad4(smallQuad: 2)
        case .quad4BottomRight: return MultiviewPane.quad4(smallQuad: 3)
        case .large5TopLeft: return MultiviewPane.large5(largeCol: 0, largeRow: 0)
        case .large5TopRight: return MultiviewPane.large5(largeCol: 1, largeRow: 0)
        case .large5BottomLeft: return MultiviewPane.large5(largeCol: 0, largeRow: 1)
        case .large5BottomRight: return MultiviewPane.large5(largeCol: 1, largeRow: 1)
        case .grid3x3:
            return MultiviewPane.grid(cols: 3, rows: 3, x: 0, y: 0, width: 1, height: 1)
        case .grid4x4:
            return MultiviewPane.grid(cols: 4, rows: 4, x: 0, y: 0, width: 1, height: 1)
        default:
            return MultiviewPane.grid(cols: 2, rows: 2, x: 0, y: 0, width: 1, height: 1)
        }
    }
}

struct MultiviewPane {
    var x: Float
    var y: Float
    var width: Float
    var height: Float

    static func grid(cols: Int, rows: Int, x: Float, y: Float, width: Float, height: Float) -> [MultiviewPane] {
        return (0..<(cols * rows)).map { i in
            let col = i % cols
            let row = i / cols
            let x0 = x + width * Float(col) / Float(cols)
            let y0 = y + height * Float(row) / Float(rows)
            let x1 = x + width * Float(col + 1) / Float(cols)
            let y1 = y + height * Float(row + 1) / Float(rows)
            return MultiviewPane(x: x0, y: y0, width: x1 - x0, height: y1 - y0)
        }
    }

    static func quad4(smallQuad: Int) -> [MultiviewPane] {
        (0..<4).flatMap { quad -> [MultiviewPane] in
            let x = Float(quad % 2) * 0.5
            let y = Float(quad / 2) * 0.5
            if quad == smallQuad {
                return grid(cols: 2, rows: 2, x: x, y: y, width: 0.5, height: 0.5)
            }
            return [MultiviewPane(x: x, y: y, width: 0.5, height: 0.5)]
        }
    }

    static func large5(largeCol: Int, largeRow: Int) -> [MultiviewPane] {
        let x0 = Float(largeCol) / 3
        let y0 = Float(largeRow) / 3
        let x1 = Float(largeCol + 2) / 3
        let y1 = Float(largeRow + 2) / 3
        var panes = [MultiviewPane(x: x0, y: y0, width: x1 - x0, height: y1 - y0)]
        for row in 0..<3 {
            for col in 0..<3 {
                if col >= largeCol && col < largeCol + 2 && row >= largeRow && row < largeRow + 2 {
                    continue
                }
                let sx0 = Float(col) / 3
                let sy0 = Float(row) / 3
                let sx1 = Float(col + 1) / 3
                let sy1 = Float(row + 1) / 3
                panes.append(MultiviewPane(x: sx0, y: sy0, width: sx1 - sx0, height: sy1 - sy0))
            }
        }
        return panes
    }
}

struct MultiviewLayout: Identifiable, Codable {
    var id: UInt64
    var name: String
    var monitorId: UInt64 = 0
    var previewUnitId: UInt64 = 1
    var programUnitId: UInt64 = 1
    var presentInterval: UInt32 = 0
    var template: MultiviewTemplate = .previewProgram8
    var tiles: [MvSlot] = Array(repeating: MvSlot(), count: 10)
    var previewLabelFollow: Bool = true
    var previewLabel: String = ""
    var programLabelFollow: Bool = true
    var programLabel: String = ""
    var labelAnchor: MvLabelAnchor?
    var labelSize: Float?
    var labelUnit: MvLabelUnit?
    var alwaysOnTop: Bool = true
    var gpuId: UInt64 { EIVIZ_MULTIVIEW_BASE | id }

    enum CodingKeys: String, CodingKey {
        case id, name, previewUnitId, programUnitId, presentInterval, tiles, template
        case previewLabelFollow, previewLabel, programLabelFollow, programLabel
        case labelAnchor, labelSize, labelUnit, alwaysOnTop
    }

    init(
        id: UInt64,
        name: String,
        monitorId: UInt64 = 0,
        previewUnitId: UInt64 = 1,
        programUnitId: UInt64 = 1,
        presentInterval: UInt32 = 0,
        template: MultiviewTemplate = .previewProgram8,
        tiles: [MvSlot] = Array(repeating: MvSlot(), count: 10),
        previewLabelFollow: Bool = true,
        previewLabel: String = "",
        programLabelFollow: Bool = true,
        programLabel: String = "",
        labelAnchor: MvLabelAnchor? = nil,
        labelSize: Float? = nil,
        labelUnit: MvLabelUnit? = nil,
        alwaysOnTop: Bool = true
    ) {
        self.id = id
        self.name = name
        self.monitorId = monitorId
        self.previewUnitId = previewUnitId
        self.programUnitId = programUnitId
        self.presentInterval = presentInterval
        self.template = template
        self.tiles = tiles
        self.previewLabelFollow = previewLabelFollow
        self.previewLabel = previewLabel
        self.programLabelFollow = programLabelFollow
        self.programLabel = programLabel
        self.labelAnchor = labelAnchor
        self.labelSize = labelSize
        self.labelUnit = labelUnit
        self.alwaysOnTop = alwaysOnTop
        ensureTiles()
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        id = try container.decode(UInt64.self, forKey: .id)
        name = try container.decodeIfPresent(String.self, forKey: .name) ?? "Multiview \(id)"
        previewUnitId = try container.decodeIfPresent(UInt64.self, forKey: .previewUnitId) ?? 1
        programUnitId = try container.decodeIfPresent(UInt64.self, forKey: .programUnitId) ?? 1
        presentInterval = try container.decodeIfPresent(UInt32.self, forKey: .presentInterval) ?? 0
        template = try container.decodeIfPresent(MultiviewTemplate.self, forKey: .template) ?? .previewProgram8
        tiles = try container.decodeIfPresent([MvSlot].self, forKey: .tiles) ?? []
        previewLabelFollow = try container.decodeIfPresent(Bool.self, forKey: .previewLabelFollow) ?? true
        previewLabel = try container.decodeIfPresent(String.self, forKey: .previewLabel) ?? ""
        programLabelFollow = try container.decodeIfPresent(Bool.self, forKey: .programLabelFollow) ?? true
        programLabel = try container.decodeIfPresent(String.self, forKey: .programLabel) ?? ""
        labelAnchor = try container.decodeIfPresent(MvLabelAnchor.self, forKey: .labelAnchor)
        labelSize = try container.decodeIfPresent(Float.self, forKey: .labelSize)
        labelUnit = try container.decodeIfPresent(MvLabelUnit.self, forKey: .labelUnit)
        alwaysOnTop = try container.decodeIfPresent(Bool.self, forKey: .alwaysOnTop) ?? true
        ensureTiles()
    }

    func resolvedLabelSize(_ settings: SessionSettings) -> Float {
        let size = labelSize ?? settings.multiviewLabelSize
        return min(200, max(1, size > 0 ? size : 18))
    }

    func resolvedLabelUnit(_ settings: SessionSettings) -> MvLabelUnit {
        labelUnit ?? settings.multiviewLabelUnit
    }

    func resolvedLabelAnchor(_ settings: SessionSettings) -> MvLabelAnchor {
        labelAnchor ?? settings.multiviewLabelAnchor
    }

    mutating func ensureTiles() {
        absorbFixedBusPanes()
        let want = template.tileCount
        if tiles.count < want {
            tiles.append(contentsOf: Array(repeating: MvSlot(), count: want - tiles.count))
        }
        if tiles.count > want {
            tiles.removeLast(tiles.count - want)
        }
    }

    mutating func seedDefaultBuses(_ unitId: UInt64) {
        guard unitId != 0, tiles.count >= 2, tiles.allSatisfy({ $0.kind == .none }) else { return }
        tiles[0].kind = .muPreview
        tiles[0].sourceId = unitId
        tiles[1].kind = .muProgram
        tiles[1].sourceId = unitId
    }

    private mutating func absorbFixedBusPanes() {
        let buses = [
            MvSlot(
                kind: .muPreview,
                sourceId: max(1, previewUnitId),
                labelFollow: previewLabelFollow,
                label: previewLabel
            ),
            MvSlot(
                kind: .muProgram,
                sourceId: max(1, programUnitId),
                labelFollow: programLabelFollow,
                label: programLabel
            )
        ]
        switch (template, tiles.count) {
        case (.previewProgram2, 2), (.previewProgram8, 8), (.previewProgram8Left, 8):
            tiles.insert(contentsOf: buses, at: 0)
        case (.previewProgram8Bottom, 8), (.previewProgram8Right, 8):
            tiles.append(contentsOf: buses)
        default:
            break
        }
    }
}

struct MuAudio: Codable, Hashable {
    var deviceKind: AudioDeviceKind = .none
    var deviceId: String = ""
    var mapLeft: Int32 = 0
    var mapRight: Int32 = 1
    var gain: Float = 1
    var mute: Bool = false
}

struct HeadphoneEntry: Codable, Hashable {
    var deviceKind: AudioDeviceKind = .none
    var deviceId: String = ""
    var mapLeft: Int32 = 0
    var mapRight: Int32 = 1
}

struct RgbColor: Codable, Equatable, Hashable {
    var r: UInt8
    var g: UInt8
    var b: UInt8

    static let previewDefault = RgbColor(r: 0, g: 255, b: 0)
    static let programDefault = RgbColor(r: 255, g: 0, b: 0)
    static let inactiveDefault = RgbColor(r: 64, g: 64, b: 64)
}

enum MvLabelUnit: String, Codable {
    case px = "Px"
    case percent = "Percent"
}

enum MvLabelAnchor: String, Codable {
    case top = "Top"
    case bottom = "Bottom"
}

enum GpuRenderer: String, Codable, CaseIterable {
    case auto = "Auto"
    case dx12 = "Dx12"
    case vulkan = "Vulkan"
    case metal = "Metal"

    var abi: UInt32 {
        switch self {
        case .auto: return 0
        case .dx12: return 1
        case .vulkan: return 2
        case .metal: return 3
        }
    }

    var createAbi: UInt32 {
        switch self {
        case .dx12, .vulkan: return 0
        default: return abi
        }
    }
}

struct SessionSettings: Codable {
    var masterFpsNum: UInt32 = 60_000
    var masterFpsDen: UInt32 = 1_001

    func frames(for value: UInt32, unit: UInt32) -> UInt32 {
        if unit == EIVIZ_DURATION_MS {
            return UInt32(max(1, (Double(value) * Double(masterFpsNum) / Double(max(1, masterFpsDen)) / 1000.0).rounded()))
        }
        return max(1, value)
    }

    func wallMs(_ frames: UInt32) -> UInt32 {
        UInt32(max(1, (Double(frames) * 1000.0 * Double(masterFpsDen) / Double(max(1, masterFpsNum))).rounded()))
    }
    var defaultWidth: UInt32 = 1920
    var defaultHeight: UInt32 = 1080
    var theme: String = "Charcoal"
    var defaultMultiviewUnitId: UInt64 = 1
    var frameBufferFrames: UInt32 = 3
    var defaultPresentInterval: UInt32 = 3
    /// Presentation interval for the replay deck's monitors. Zero follows
    /// `defaultPresentInterval`, the same rule the Windows settings window uses.
    var replayPresentInterval: UInt32 = 0
    var flipSwapchainLimit: UInt32 = 0
    var internalColorFormat: InternalColorFormat = .uyvy
    var rebarOptimization: Bool?
    var rebarDirectSample: Bool?
    var ndiGpuUpload: Bool?
    var previewColor: RgbColor = .previewDefault
    var programColor: RgbColor = .programDefault
    var inactiveColor: RgbColor = .inactiveDefault
    var multiviewLabelSize: Float = 18
    var multiviewLabelUnit: MvLabelUnit = .px
    var multiviewLabelAnchor: MvLabelAnchor = .bottom
    var lastSessionPath: String?
    var vmixApiEnabled: Bool = true
    var vmixApiPort: UInt32 = 8088
    var vmixApiUser: String = ""
    var vmixApiPassword: String = ""
    var vmixTcpEnabled: Bool = true
    var nativeApiEnabled: Bool = true
    var nativeApiPort: UInt32 = 9400

    var rebarOptimizationEnabled: Bool { rebarOptimization != false }
    var ndiGpuUploadEnabled: Bool { ndiGpuUpload != false }

    var resolvedPresentInterval: UInt32 {
        let frames = defaultPresentInterval == 0 ? 3 : defaultPresentInterval
        return max(1, min(8, frames))
    }

    init() {}

    private enum LegacyRendererKey: String, CodingKey {
        case renderer
    }

    init(from decoder: Decoder) throws {
        let container = try decoder.container(keyedBy: CodingKeys.self)
        masterFpsNum = try container.decodeIfPresent(UInt32.self, forKey: .masterFpsNum) ?? 60_000
        masterFpsDen = try container.decodeIfPresent(UInt32.self, forKey: .masterFpsDen) ?? 1_001
        defaultWidth = try container.decodeIfPresent(UInt32.self, forKey: .defaultWidth) ?? 1920
        defaultHeight = try container.decodeIfPresent(UInt32.self, forKey: .defaultHeight) ?? 1080
        theme = try container.decodeIfPresent(String.self, forKey: .theme) ?? "Charcoal"
        defaultMultiviewUnitId = try container.decodeIfPresent(UInt64.self, forKey: .defaultMultiviewUnitId) ?? 1
        frameBufferFrames = try container.decodeIfPresent(UInt32.self, forKey: .frameBufferFrames) ?? 3
        defaultPresentInterval = try container.decodeIfPresent(UInt32.self, forKey: .defaultPresentInterval) ?? 3
        replayPresentInterval = try container.decodeIfPresent(UInt32.self, forKey: .replayPresentInterval) ?? 0
        let flip = try container.decodeIfPresent(UInt32.self, forKey: .flipSwapchainLimit) ?? 0
        flipSwapchainLimit = [0, 4, 6, 8, 10, 12, 16].contains(flip) ? flip : 0
        internalColorFormat = try container.decodeIfPresent(InternalColorFormat.self, forKey: .internalColorFormat) ?? .uyvy
        let legacy = try decoder.container(keyedBy: LegacyRendererKey.self)
        _ = try legacy.decodeIfPresent(GpuRenderer.self, forKey: .renderer)
        rebarOptimization = try container.decodeIfPresent(Bool.self, forKey: .rebarOptimization)
        rebarDirectSample = try container.decodeIfPresent(Bool.self, forKey: .rebarDirectSample)
        ndiGpuUpload = try container.decodeIfPresent(Bool.self, forKey: .ndiGpuUpload)
        previewColor = try container.decodeIfPresent(RgbColor.self, forKey: .previewColor) ?? .previewDefault
        programColor = try container.decodeIfPresent(RgbColor.self, forKey: .programColor) ?? .programDefault
        inactiveColor = try container.decodeIfPresent(RgbColor.self, forKey: .inactiveColor) ?? .inactiveDefault
        multiviewLabelSize = try container.decodeIfPresent(Float.self, forKey: .multiviewLabelSize) ?? 18
        multiviewLabelUnit = try container.decodeIfPresent(MvLabelUnit.self, forKey: .multiviewLabelUnit) ?? .px
        multiviewLabelAnchor = try container.decodeIfPresent(MvLabelAnchor.self, forKey: .multiviewLabelAnchor) ?? .bottom
        lastSessionPath = try container.decodeIfPresent(String.self, forKey: .lastSessionPath)
        vmixApiEnabled = try container.decodeIfPresent(Bool.self, forKey: .vmixApiEnabled) ?? true
        vmixApiPort = try container.decodeIfPresent(UInt32.self, forKey: .vmixApiPort) ?? 8088
        if vmixApiPort == 0 { vmixApiPort = 8088 }
        vmixApiUser = try container.decodeIfPresent(String.self, forKey: .vmixApiUser) ?? ""
        vmixApiPassword = try container.decodeIfPresent(String.self, forKey: .vmixApiPassword) ?? ""
        vmixTcpEnabled = try container.decodeIfPresent(Bool.self, forKey: .vmixTcpEnabled) ?? true
        nativeApiEnabled = try container.decodeIfPresent(Bool.self, forKey: .nativeApiEnabled) ?? true
        nativeApiPort = try container.decodeIfPresent(UInt32.self, forKey: .nativeApiPort) ?? 9400
        if nativeApiPort == 0 { nativeApiPort = 9400 }
    }
}

enum JSONValue: Codable, Equatable {
    case object([String: JSONValue])
    case array([JSONValue])
    case string(String)
    case number(Double)
    case bool(Bool)
    case null

    init(from decoder: Decoder) throws {
        let container = try decoder.singleValueContainer()
        if container.decodeNil() {
            self = .null
        } else if let value = try? container.decode(Bool.self) {
            self = .bool(value)
        } else if let value = try? container.decode(Double.self) {
            self = .number(value)
        } else if let value = try? container.decode(String.self) {
            self = .string(value)
        } else if let value = try? container.decode([String: JSONValue].self) {
            self = .object(value)
        } else if let value = try? container.decode([JSONValue].self) {
            self = .array(value)
        } else {
            throw DecodingError.dataCorruptedError(in: container, debugDescription: "unsupported JSON")
        }
    }

    func encode(to encoder: Encoder) throws {
        var container = encoder.singleValueContainer()
        switch self {
        case .null: try container.encodeNil()
        case .bool(let value): try container.encode(value)
        case .number(let value): try container.encode(value)
        case .string(let value): try container.encode(value)
        case .object(let value): try container.encode(value)
        case .array(let value): try container.encode(value)
        }
    }
}

struct MixerSessionData: Codable {
    var version: Int = 2
    var settings = SessionSettings()
    var inputs: [InputEntry] = []
    var scenes: [SceneEntry] = []
    var scenePresets: [SceneLayoutPreset] = []
    var units: [MixingUnitEntry] = []
    var transitions: [TransitionPreset] = []
    var overlays: [OverlaySlot] = []
    var nextOverlayId: UInt64 = 1
    var outputs: [OutputEntry] = []
    var streamEncoders: [StreamEncoderEntry] = []
    var multiviews: [MultiviewLayout] = []
    var headphone = HeadphoneEntry()
    var inputTags: [String] = []
    var sceneTags: [String] = []
    var replayTags: [String] = []
    var nextInputId: UInt64 = 10
    var nextSceneId: UInt64 = 1
    var nextUnitId: UInt64 = 2
    var nextMonitorId: UInt64 = 1000
    var nextOutputId: UInt64 = 100
    var nextStreamEncoderId: UInt64 = 1
    var nextMultiviewId: UInt64 = 1
    var selectedUnitId: UInt64 = 1
    var headphoneCopyMonitor: Bool = false
    var headphoneListenKind: UInt32 = 0
    var headphoneListenId: UInt64 = 0
    var replay: JSONValue?

    enum CodingKeys: String, CodingKey {
        case version, settings, inputs, scenes, scenePresets, units, transitions, overlays, nextOverlayId, outputs, streamEncoders, multiviews, headphone
        case inputTags, sceneTags, replayTags
        case nextInputId, nextSceneId, nextUnitId, nextOutputId, nextStreamEncoderId, nextMultiviewId
        case selectedUnitId, headphoneCopyMonitor, headphoneListenKind, headphoneListenId, replay
    }

    static func `default`() -> MixerSessionData {
        var session = MixerSessionData()
        session.inputs = [
            InputEntry(id: EIVIZ_SRC_COLOR, name: "Color Red", kind: .color, colorR: 1),
            InputEntry(id: EIVIZ_SRC_BARS, name: "SMPTE HD Bars", kind: .bars, scroll: true, toneHz: 1000),
            InputEntry(id: EIVIZ_SRC_BLACK, name: "Black", kind: .black, colorR: 0, colorG: 0, colorB: 0),
            InputEntry(id: EIVIZ_SRC_BLUE, name: "Blue", kind: .color, colorR: 0, colorG: 0, colorB: 1)
        ]
        session.transitions = [
            TransitionPreset(kind: EIVIZ_TRANSITION_CUT, durationValue: 1, swap: true),
            TransitionPreset(kind: EIVIZ_TRANSITION_FADE, durationValue: 30, swap: true)
        ]
        session.units = [MixingUnitEntry(id: 1, name: "Mixing Unit 1")]
        for index in session.inputs.indices {
            session.inputs[index].audioUnits = [1]
        }
        session.addScene(name: "Scene 1", input: EIVIZ_SRC_BARS)
        session.seedPreviewAnimation()
        session.addScene(name: "Scene 2", input: EIVIZ_SRC_COLOR)
        session.units[0].previewSceneId = session.scenes[0].id
        session.units[0].programSceneId = session.scenes[1].id
        session.outputs = [
            OutputEntry(
                id: session.nextOutputId,
                name: "eiviz-pgm",
                transport: .omt,
                useGpu: false,
                audioUnitId: 1,
                width: session.settings.defaultWidth,
                height: session.settings.defaultHeight,
                fpsNum: session.settings.masterFpsNum,
                fpsDen: session.settings.masterFpsDen
            )
        ]
        session.nextOutputId += 1
        return session
    }

    @discardableResult
    mutating func addScene(name: String, input: UInt64?) -> SceneEntry {
        let scene = SceneEntry(
            id: nextSceneId,
            name: name,
            monitorId: nextMonitorId,
            layers: input.map { [SceneLayer(inputId: $0)] } ?? []
        )
        nextSceneId += 1
        nextMonitorId += 1
        scenes.append(scene)
        return scene
    }

    /// Blue plate on the bars scene. Play walks it to the lower third, then back to the corner.
    private mutating func seedPreviewAnimation() {
        guard !scenes.isEmpty, !scenes[0].layers.isEmpty else { return }
        scenes[0].layers[0].layerId = 1
        scenes[0].layers[0].z = 0
        scenes[0].layers.append(SceneLayer(
            inputId: EIVIZ_SRC_BLUE,
            x: 0.72, y: 0.06, width: 0.22, height: 0.16, z: 1, layerId: 2
        ))
        scenes[0].states = [
            SceneState(
                id: 1,
                name: "Lower third",
                layers: [Self.plateKey(0.06, 0.72, 0.55, 0.2)],
                enter: Motion(durationFrames: 45, easing: EIVIZ_EASING_OUT)
            ),
            SceneState(
                id: 2,
                name: "Bug",
                layers: [Self.plateKey(0.72, 0.06, 0.22, 0.16)],
                enter: Motion(durationFrames: 30, easing: EIVIZ_EASING_IN_OUT)
            )
        ]
        scenes[0].sequences = [
            SceneSequence(
                id: 1,
                name: "Lower third",
                steps: [
                    SequenceStep(stateId: 1, holdFrames: 20),
                    SequenceStep(stateId: 2, holdFrames: 20)
                ]
            )
        ]
    }

    private static func plateKey(_ x: Float, _ y: Float, _ width: Float, _ height: Float) -> LayerKey {
        LayerKey(
            layerId: 2,
            geom: SceneLayerGeom(x: x, y: y, width: width, height: height, opacity: 1, z: 1)
        )
    }

    @discardableResult
    mutating func addMultiview(unitId: UInt64) -> MultiviewLayout {
        var layout = MultiviewLayout(
            id: nextMultiviewId,
            name: "Multiview \(nextMultiviewId)",
            monitorId: nextMonitorId,
            previewUnitId: unitId,
            programUnitId: unitId,
            labelAnchor: settings.multiviewLabelAnchor,
            labelSize: settings.multiviewLabelSize,
            labelUnit: settings.multiviewLabelUnit
        )
        layout.seedDefaultBuses(unitId)
        nextMultiviewId += 1
        nextMonitorId += 1
        multiviews.append(layout)
        return layout
    }

    mutating func assignMonitors() {
        if nextMonitorId < 1000 { nextMonitorId = 1000 }
        // Monitor ids an earlier pass already handed out — a rebuilt copy of this
        // session with decks open — stay theirs: the counter moves past the highest
        // one, or the next fresh allocation (1000 and up) hands out a collision.
        let carried = (scenes.map(\.monitorId) + multiviews.map(\.monitorId)).filter { $0 > 0 }
        nextMonitorId = max(nextMonitorId, (carried.max() ?? 0) + 1)
        for i in scenes.indices where scenes[i].monitorId == 0 {
            scenes[i].monitorId = nextMonitorId
            nextMonitorId += 1
        }
        for i in multiviews.indices where multiviews[i].monitorId == 0 {
            multiviews[i].monitorId = nextMonitorId
            nextMonitorId += 1
        }
        for i in units.indices where units[i].audio.deviceKind == .wasapi {
            units[i].audio.deviceKind = .coreAudio
        }
        if headphone.deviceKind == .wasapi {
            headphone.deviceKind = .coreAudio
        }
    }

    mutating func mergeTagCatalogs() {
        inputTags = TagCatalog.normalizeList(inputTags)
        sceneTags = TagCatalog.normalizeList(sceneTags)
        for i in inputs.indices {
            TagCatalog.replace(&inputs[i].tags, inputs[i].tags)
            TagCatalog.mergeInto(&inputTags, inputs[i].tags)
        }
        for i in scenes.indices {
            TagCatalog.replace(&scenes[i].tags, scenes[i].tags)
            TagCatalog.mergeInto(&sceneTags, scenes[i].tags)
        }
    }
}

enum SessionFile {
    static func encode(_ session: MixerSessionData) throws -> Data {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        return try encoder.encode(session)
    }

    static func decode(_ data: Data) throws -> MixerSessionData {
        var object = (try JSONSerialization.jsonObject(with: data) as? [String: Any]) ?? [:]
        if object["headphoneListenKind"] == nil { object["headphoneListenKind"] = 0 }
        if object["headphoneListenId"] == nil { object["headphoneListenId"] = 0 }
        if object["streamEncoders"] == nil { object["streamEncoders"] = [] }
        if object["nextStreamEncoderId"] == nil { object["nextStreamEncoderId"] = 1 }
        let patched = try JSONSerialization.data(withJSONObject: object)
        var session = try JSONDecoder().decode(MixerSessionData.self, from: patched)
        session.assignMonitors()
        session.mergeTagCatalogs()
        return session
    }
}

struct AudioDevice: Identifiable, Hashable {
    var kind: UInt32
    var channels: UInt32
    var id: String
    var name: String
    /// 0 render, 1 capture, 2 both. Matches AUDIO_DIR_* in the mixer.
    var direction: UInt32 = 0
}

struct AudioProcess: Decodable, Identifiable, Hashable {
    var name: String
    var exe: String
    var aumid: String = ""
    var id: String { exe + "|" + aumid }
}

struct VideoCaptureDevice: Identifiable, Hashable {
    var id: String
    var name: String
}

struct CaptureMode: Identifiable, Hashable {
    var width: UInt32
    var height: UInt32
    var fpsNum: UInt32
    var fpsDen: UInt32
    var format: UInt32 = 0
    var id: String { "\(width)x\(height)@\(fpsNum)/\(fpsDen)/\(format)" }
    var label: String {
        let fps = fpsDen == 0 ? 0 : Double(fpsNum) / Double(max(1, fpsDen))
        return String(format: "%ux%u %.2f fps", width, height, fps)
    }
}
