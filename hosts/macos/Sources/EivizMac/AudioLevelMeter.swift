import SwiftUI

/// Vertical stereo level meter with OBS-style ballistics.
///
/// The mixer hands the host a peak pair 20 times a second. Drawing those numbers
/// straight into the bars makes them step and snap, so the meter runs its own
/// release on the display clock: attack is instant, the bars fall at a fixed dB
/// rate, and a peak-hold line keeps the loudest recent level visible. The green /
/// yellow / red zones are part of the gradient, so a level always has the same
/// colour no matter how tall the meter is drawn.
struct AudioLevelMeter: View {
    var left: Float
    var right: Float
    var height: CGFloat = 96
    var showsScale = true

    var body: some View {
        HStack(alignment: .bottom, spacing: 4) {
            AudioMeterBars(left: left, right: right, height: height)
            if showsScale {
                AudioMeterScale(height: height)
                    .frame(width: AudioMeterScale.width)
            }
        }
        .frame(height: height)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(L10n.t("audio.level"))
        .accessibilityValue("L \(AudioMeter.dbLabel(left)), R \(AudioMeter.dbLabel(right))")
    }
}

/// A channel strip meter that carries its own fader: the vertical thumb on the
/// left is the gain, the bars on the right are the live level. Keeping both in
/// one block means the operated value and the measured value are read in the
/// same place, the way a mixer channel reads.
struct AudioLevelFader: View {
    var left: Float
    var right: Float
    var gain: Float
    var height: CGFloat = 96
    var onSet: (Float) -> Void
    var onEnd: () -> Void

    @State private var dragging = false

    private static let thumbHeight: CGFloat = 11
    private static let thumbWidth: CGFloat = 16
    private static let faderWidth: CGFloat = 22

    var body: some View {
        let usable = max(1, height - Self.thumbHeight)
        let value = CGFloat(AudioMeter.slider(fromGain: gain))
        HStack(alignment: .bottom, spacing: 4) {
            fader
                .frame(width: Self.faderWidth, height: height)
                .overlay(alignment: .top) {
                    thumb
                        .offset(y: (1 - value) * usable)
                        .allowsHitTesting(false)
                }
                .contentShape(Rectangle())
                .gesture(faderGesture(usable: usable))
            AudioMeterBars(left: left, right: right, height: height)
            AudioMeterScale(height: height)
                .frame(width: AudioMeterScale.width)
        }
        .frame(height: height)
        .help(L10n.t("audio.gain"))
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(L10n.t("audio.gain"))
        .accessibilityValue(AudioMeter.dbLabel(gain))
        .accessibilityAdjustableAction { direction in
            let slider = AudioMeter.slider(fromGain: gain)
            let step = direction == .increment ? 1.0 / 72.0 : -1.0 / 72.0
            onSet(AudioMeter.gain(fromSlider: min(1, max(0, slider + step))))
            onEnd()
        }
    }

    private var fader: some View {
        ZStack(alignment: .top) {
            Capsule()
                .fill(EivizTheme.isDark ? Color.white.opacity(0.10) : Color.black.opacity(0.10))
                .frame(width: 6)
                .frame(maxHeight: .infinity)
            // Unity gain sits a little below the top: mark it so the fader and
            // the meter's own scale cannot be mistaken for each other.
            Rectangle()
                .fill(EivizTheme.isDark ? Color.white.opacity(0.35) : Color.black.opacity(0.28))
                .frame(width: 10, height: 1)
                .offset(y: (1 - CGFloat(AudioMeter.slider(fromGain: 1))) * (height - Self.thumbHeight) + Self.thumbHeight / 2)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    private var thumb: some View {
        RoundedRectangle(cornerRadius: 2)
            .fill(dragging ? Color.accentColor : Color.white.opacity(0.92))
            .overlay(
                RoundedRectangle(cornerRadius: 2)
                    .stroke(Color.black.opacity(0.45), lineWidth: 0.5)
            )
            .overlay(
                Capsule()
                    .fill(Color.black.opacity(0.35))
                    .frame(width: 8, height: 1)
            )
            .frame(width: Self.thumbWidth, height: Self.thumbHeight)
            .shadow(color: .black.opacity(0.45), radius: 1, y: 0.5)
    }

    private func faderGesture(usable: CGFloat) -> some Gesture {
        DragGesture(minimumDistance: 2)
            .onChanged { gesture in
                dragging = true
                let raw = 1 - (gesture.location.y - Self.thumbHeight / 2) / usable
                onSet(AudioMeter.gain(fromSlider: Double(min(1, max(0, raw)))))
            }
            .onEnded { _ in
                dragging = false
                onEnd()
            }
    }
}

/// The two vertical bars. Kept separate so a fader can sit beside them.
struct AudioMeterBars: View {
    var left: Float
    var right: Float
    var height: CGFloat

    @State private var ballistics = AudioMeterBallistics()

    static let barWidth: CGFloat = 12
    static let barGap: CGFloat = 4
    static var width: CGFloat { barWidth * 2 + barGap }

    var body: some View {
        TimelineView(.animation(minimumInterval: 1.0 / 30.0)) { timeline in
            Canvas { context, size in
                let snapshot = ballistics.snapshot(left: left, right: right, at: timeline.date)
                draw(snapshot, in: &context, size: size)
            }
        }
        .frame(width: Self.width, height: height)
    }

    private func draw(
        _ snapshot: AudioMeterBallistics.Snapshot,
        in context: inout GraphicsContext,
        size: CGSize
    ) {
        let dark = EivizTheme.isDark
        let track = dark ? Color(white: 0.13) : Color(white: 0.85)
        let border = dark ? Color.white.opacity(0.10) : Color.black.opacity(0.12)
        let tick = dark ? Color.white : Color.black
        let hold = dark ? Color.white : Color.black
        let barWidth = Self.barWidth

        for (index, level) in [snapshot.left, snapshot.right].enumerated() {
            let x = CGFloat(index) * (barWidth + Self.barGap)
            let rect = CGRect(x: x, y: 0, width: barWidth, height: size.height)
            let path = Path(roundedRect: rect, cornerRadius: 1)
            context.fill(path, with: .color(track))
            context.stroke(path, with: .color(border), lineWidth: 0.5)

            let filled = CGFloat(max(0, min(1, level))) * size.height
            if filled > 0.5 {
                let fillRect = CGRect(x: x, y: size.height - filled, width: barWidth, height: filled)
                context.drawLayer { layer in
                    layer.clip(to: path)
                    layer.fill(
                        Path(fillRect),
                        with: .linearGradient(
                            Self.zones,
                            startPoint: CGPoint(x: 0, y: size.height),
                            endPoint: CGPoint(x: 0, y: 0)
                        )
                    )
                }
            }

            let marker = index == 0 ? snapshot.holdLeft : snapshot.holdRight
            if marker > 0.002 {
                let y = size.height - CGFloat(marker) * size.height
                let line = CGRect(x: x - 0.5, y: y - 0.75, width: barWidth + 1, height: 1.5)
                context.fill(Path(roundedRect: line, cornerRadius: 0.75), with: .color(hold.opacity(0.85)))
            }
        }

        // A faint ruler through the bars keeps the colour zones readable at a glance.
        for db in stride(from: -54, through: 0, by: 6) {
            let y = (1 - CGFloat(AudioMeter.normalized(db: Float(db)))) * size.height
            let strong = db % 12 == 0
            let line = CGRect(x: 0, y: y, width: size.width, height: strong ? 1 : 0.5)
            context.fill(Path(line), with: .color(tick.opacity(strong ? 0.20 : 0.09)))
        }
    }

    private static var zones: Gradient {
        Gradient(stops: [
            .init(color: Color(red: 0.30, green: 0.72, blue: 0.33), location: 0),
            .init(color: Color(red: 0.30, green: 0.72, blue: 0.33), location: CGFloat(AudioMeter.normalized(db: -20))),
            .init(color: Color(red: 0.96, green: 0.72, blue: 0.14), location: CGFloat(AudioMeter.normalized(db: -20))),
            .init(color: Color(red: 0.96, green: 0.72, blue: 0.14), location: CGFloat(AudioMeter.normalized(db: -9))),
            .init(color: Color(red: 0.85, green: 0.22, blue: 0.20), location: CGFloat(AudioMeter.normalized(db: -9))),
            .init(color: Color(red: 0.85, green: 0.22, blue: 0.20), location: 1),
        ])
    }
}

/// Static dB ruler beside the bars. Mirrors the ticks drawn inside the bars.
struct AudioMeterScale: View {
    var height: CGFloat

    static let width: CGFloat = 18
    private static let marks: [(db: Int, label: String)] = [
        (0, "0"), (-12, "−12"), (-24, "−24"), (-36, "−36"), (-48, "−48"), (-60, "−60"),
    ]

    var body: some View {
        Canvas { context, size in
            for mark in Self.marks {
                let raw = (1 - CGFloat(AudioMeter.normalized(db: Float(mark.db)))) * size.height
                let y = min(size.height - 4, max(4, raw))
                let text = Text(mark.label)
                    .font(.system(size: 7))
                    .foregroundStyle(EivizTheme.dim)
                context.draw(text, at: CGPoint(x: 0, y: y), anchor: .leading)
            }
        }
        .accessibilityHidden(true)
    }
}

/// Peak ballistics shared by the meters.
///
/// Kept as a plain reference type: the state only moves inside the `Canvas`
/// renderer, which runs on the main thread for a default (synchronous) canvas.
final class AudioMeterBallistics: @unchecked Sendable {
    struct Snapshot {
        var left: Float
        var right: Float
        var holdLeft: Float
        var holdRight: Float
    }

    private var left: Float = 0
    private var right: Float = 0
    private var holdLeft: Float = 0
    private var holdRight: Float = 0
    private var holdLeftUntil = Date.distantPast
    private var holdRightUntil = Date.distantPast
    private var last: Date?

    /// Full scale (60 dB) per second.
    private static let releaseRate: Float = 30.0 / 60.0
    private static let holdFallRate: Float = 36.0 / 60.0
    private static let holdSeconds: TimeInterval = 1.4

    func snapshot(left targetLeft: Float, right targetRight: Float, at date: Date) -> Snapshot {
        let dt: Float
        if let last {
            dt = min(max(Float(date.timeIntervalSince(last)), 0), 0.25)
        } else {
            dt = 0
        }
        self.last = date

        let targetL = AudioMeter.normalized(linear: targetLeft)
        let targetR = AudioMeter.normalized(linear: targetRight)
        left = Self.release(from: left, to: targetL, dt: dt)
        right = Self.release(from: right, to: targetR, dt: dt)
        (holdLeft, holdLeftUntil) = Self.hold(current: holdLeft, until: holdLeftUntil, level: left, dt: dt, now: date)
        (holdRight, holdRightUntil) = Self.hold(current: holdRight, until: holdRightUntil, level: right, dt: dt, now: date)

        return Snapshot(left: left, right: right, holdLeft: holdLeft, holdRight: holdRight)
    }

    private static func release(from current: Float, to target: Float, dt: Float) -> Float {
        if target >= current {
            return target
        }
        return max(target, current - releaseRate * dt)
    }

    private static func hold(
        current: Float,
        until: Date,
        level: Float,
        dt: Float,
        now: Date
    ) -> (Float, Date) {
        if level >= current {
            return (level, now.addingTimeInterval(holdSeconds))
        }
        guard now > until else {
            return (current, until)
        }
        return (max(level, current - holdFallRate * dt), until)
    }
}
