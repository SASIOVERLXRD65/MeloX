import SwiftUI

struct SingControl: View {
    @Environment(PlayerStore.self) private var player
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var expanded = false
    @State private var lit = false
    @State private var dragging = false
    @State private var notice: String?
    @State private var transition: Task<Void, Never>?
    private var session: SingSession { player.sing }

    private var statusText: String? {
        switch session.phase {
        case .checking: "正在检查内置模型"
        case .preparing: "正在分析音轨，轻点取消"
        default: notice
        }
    }

    var body: some View {
        let height: CGFloat = expanded ? 84 : 44
        let fill = expanded ? CGFloat(session.level) : 0
        Capsule()
            .fill(.ultraThinMaterial)
            .overlay { Capsule().fill(.white.opacity(lit ? 0.35 : 0.08)) }
            .overlay(alignment: .bottom) {
                Rectangle().fill(.white).frame(height: height * fill)
            }
            .clipShape(Capsule())
            .overlay(alignment: .bottom) {
                SingMicrophoneGlyph(color: fill * height > 21 ? .black : .white)
                    .frame(width: 25, height: 25)
                    .frame(width: 44, height: 44)
                    .allowsHitTesting(false)
            }
            .overlay {
                if session.busy { ProgressView().tint(.white).offset(x: -36) }
            }
            .frame(width: 44, height: height)
            .contentShape(Capsule())
            .gesture(DragGesture(minimumDistance: 0)
                .onChanged { value in
                    guard expanded, abs(value.translation.height) > 2 || dragging else { return }
                    transition?.cancel()
                    dragging = true
                    session.adjust(1 - Float(value.location.y / 84))
                }
                .onEnded { _ in
                    if !dragging { activate() }
                    dragging = false
                })
            .frame(width: 44, height: 44, alignment: .bottom)
            .overlay(alignment: .trailing) {
                if let notice = statusText {
                    Text(notice).font(.caption).foregroundStyle(.white)
                        .multilineTextAlignment(.trailing).frame(width: 195, alignment: .trailing)
                        .offset(x: -54).allowsHitTesting(false)
                }
            }
            .sensoryFeedback(.selection, trigger: expanded)
            .accessibilityElement(children: .ignore)
            .accessibilityIdentifier("lyrics-sing")
            .accessibilityAddTraits(.isButton)
            .accessibilityLabel(session.busy ? Text("取消人声分离") : Text("随心唱"))
            .accessibilityValue(Text(statusText ?? session.level.formatted(.percent.precision(.fractionLength(0)))))
            .accessibilityAction { activate() }
            .accessibilityAdjustableAction { direction in
                guard expanded else { return }
                transition?.cancel()
                session.adjust(session.level + (direction == .increment ? 0.05 : -0.05))
            }
            .onChange(of: player.currentSong?.id) { reset() }
            .onChange(of: session.phase) { _, phase in
                switch phase {
                case .ready: open()
                case .failed: inform(session.reason)
                case .idle, .unavailable: reset()
                case .checking, .preparing: break
                }
            }
            .onAppear { expanded = session.phase == .ready && session.level < 1 }
            .onDisappear { transition?.cancel() }
    }

    private func reset() {
        transition?.cancel()
        notice = nil
        expanded = false
        dragging = false
        lit = false
    }

    private func inform(_ message: String) {
        reset()
        notice = message
        transition = Task {
            do { try await Task.sleep(for: .seconds(4)) } catch { return }
            notice = nil
        }
    }

    private func activate() {
        switch session.phase {
        case .unavailable: inform(session.reason)
        case .idle, .failed:
            lit = true
            notice = nil
            session.prepare()
        case .checking, .preparing: session.cancel()
        case .ready:
            if expanded {
                transition?.cancel()
                withAnimation(reduceMotion ? nil : .smooth(duration: 0.28)) {
                    session.adjust(1)
                    expanded = false
                    lit = false
                }
            } else { open() }
        }
    }

    private func open() {
        transition?.cancel()
        notice = nil
        lit = true
        let active = session
        transition = Task {
            if !reduceMotion {
                do { try await Task.sleep(for: .milliseconds(120)) } catch { return }
            }
            guard !Task.isCancelled, active === session, active.phase == .ready else { return }
            withAnimation(reduceMotion ? nil : .spring(duration: 0.34, bounce: 0.15)) {
                expanded = true
            }
            if !reduceMotion {
                do { try await Task.sleep(for: .milliseconds(220)) } catch { return }
            }
            guard !Task.isCancelled, active === session, active.phase == .ready else { return }
            withAnimation(reduceMotion ? nil : .smooth(duration: 0.35)) {
                active.adjust(0.35)
            }
        }
    }
}

        
// Original vector glyph, contained in a fixed square so the optical center
// stays anchored to the same 44-point button when the capsule expands.
private struct SingMicrophoneGlyph: View {
    let color: Color

    var body: some View {
        Canvas { context, size in
            let sx = size.width / 25
            let sy = size.height / 25
            let transform = CGAffineTransform(scaleX: sx, y: sy)
            let paint: GraphicsContext.Shading = .color(color)

            // Handheld microphone, inclined towards the upper right.
            var handle = Path()
            handle.move(to: CGPoint(x: 12.5, y: 10.0))
            handle.addLine(to: CGPoint(x: 16.0, y: 13.4))
            handle.addLine(to: CGPoint(x: 7.7, y: 21.4))
            handle.addQuadCurve(to: CGPoint(x: 4.6, y: 18.3), control: CGPoint(x: 5.1, y: 22.0))
            handle.closeSubpath()
            context.fill(handle.applying(transform), with: paint)
            let head = Path(ellipseIn: CGRect(x: 11.1, y: 2.3, width: 10.1, height: 10.1))
            context.fill(head.applying(transform), with: paint)

            // Small independent four-point glints, kept inside the same bounds.
            let glints: [(CGFloat, CGFloat, CGFloat)] = [(4.1, 5.7, 3.1), (21.0, 17.0, 2.7), (13.4, 22.3, 1.7)]
            for (x, y, radius) in glints {
                var star = Path()
                star.move(to: CGPoint(x: x, y: y - radius))
                star.addQuadCurve(to: CGPoint(x: x + radius, y: y), control: CGPoint(x: x + radius * 0.25, y: y - radius * 0.25))
                star.addQuadCurve(to: CGPoint(x: x, y: y + radius), control: CGPoint(x: x + radius * 0.25, y: y + radius * 0.25))
                star.addQuadCurve(to: CGPoint(x: x - radius, y: y), control: CGPoint(x: x - radius * 0.25, y: y + radius * 0.25))
                star.addQuadCurve(to: CGPoint(x: x, y: y - radius), control: CGPoint(x: x - radius * 0.25, y: y - radius * 0.25))
                star.closeSubpath()
                context.fill(star.applying(transform), with: paint)
            }
        }
        .accessibilityHidden(true)
    }
}
