import AppKit
import SwiftUI

enum AudioMeter {
    static func post(left: Float, right: Float, gain: Float, mute: Bool) -> (Float, Float) {
        if mute {
            return (0, 0)
        }
        let scale = max(0, gain)
        return (left * scale, right * scale)
    }

    /// Maps a linear peak to the meter's 0...1 scale, where 0 is -60 dBFS.
    static func normalized(linear: Float) -> Float {
        guard linear > 1e-5 else { return 0 }
        return normalized(db: 20 * log10(linear))
    }

    static func normalized(db: Float) -> Float {
        min(1, max(0, (db + 60) / 60))
    }

    /// Compact dB readout for the faders and accessibility values.
    static func dbLabel(_ linear: Float) -> String {
        guard linear > 1e-5 else { return "−∞ dB" }
        return String(format: "%.1f dB", 20 * log10(linear))
    }

    static func slider(fromGain gain: Float) -> Double {
        if gain <= 1e-6 {
            return 0
        }
        let db = 20 * log10(gain)
        return min(1, max(0, Double((db + 60) / 72)))
    }

    static func gain(fromSlider slider: Double) -> Float {
        if slider <= 0.001 {
            return 0
        }
        return pow(10, Float(slider * 72 - 60) / 20)
    }
}

struct AudioInputSettingsView: View {
    let inputId: UInt64
    @ObservedObject var mixer: MixerController

    var body: some View {
        if let input = mixer.session.inputs.first(where: { $0.id == inputId }) {
            let pre = mixer.peaks[input.id] ?? (0, 0)
            let post = AudioMeter.post(left: pre.0, right: pre.1, gain: input.gain, mute: input.mute)
            VStack(alignment: .leading, spacing: 12) {
                Text(input.listLabel(in: mixer.session, localFiles: !mixer.isRemote))
                    .font(.headline)
                HStack(alignment: .top, spacing: 20) {
                    meterRow(title: L10n.t("audio.pre"), left: pre.0, right: pre.1)
                    meterRow(title: L10n.t("audio.post"), left: post.0, right: post.1)
                    VStack(alignment: .leading, spacing: 8) {
                        Slider(
                            value: Binding(
                                get: { AudioMeter.slider(fromGain: input.gain) },
                                set: { mixer.applyInputAudio(id: input.id, units: input.audioUnits, gain: AudioMeter.gain(fromSlider: $0), mute: input.mute) }
                            )
                        )
                        .frame(width: 140)
                        Text(gainLabel(input.gain))
                            .font(.system(size: 11))
                            .foregroundStyle(.secondary)
                        Toggle(isOn: Binding(
                            get: { !input.mute },
                            set: { mixer.applyInputAudio(id: input.id, units: input.audioUnits, gain: input.gain, mute: !$0) }
                        )) {
                            Text("Audio")
                        }
                        .toggleStyle(OnOffToggleStyle())
                        Button {
                            mixer.toggleHeadphoneListen(kind: 2, id: input.id)
                        } label: {
                            Label(
                                L10n.t(
                                    mixer.session.headphoneListenKind == 2
                                        && mixer.session.headphoneListenId == input.id
                                        ? "audio.listening"
                                        : "audio.listen"
                                ),
                                systemImage: "headphones"
                            )
                        }
                        .buttonStyle(OnOffButtonStyle(
                            on: mixer.session.headphoneListenKind == 2
                                && mixer.session.headphoneListenId == input.id
                        ))
                    }
                }
                if input.kind != .mix {
                    HStack(spacing: 6) {
                        ForEach(mixer.session.units) { unit in
                            let sent = input.audioUnits.contains(unit.id) || mixer.inputFollows(input.id, unit: unit)
                            Button {
                                let turningOff = sent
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
                            .buttonStyle(OnOffButtonStyle(on: sent))
                            .help(L10n.format("audio.routeTip", unit.name))
                        }
                    }
                }
            }
            .padding(16)
            .frame(minWidth: 420, minHeight: 200)
            .background(EivizTheme.panel)
            .foregroundStyle(EivizTheme.text)
        } else {
            Text(L10n.t("audio.settings"))
                .padding(16)
        }
    }

    private func meterRow(title: String, left: Float, right: Float) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(title).font(.system(size: 11, weight: .semibold))
            AudioLevelMeter(left: left, right: right, height: 120)
        }
    }

    private func gainLabel(_ gain: Float) -> String {
        AudioMeter.dbLabel(gain)
    }

}
