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
                Image(systemName: "microphone.fill")
                    .font(.system(size: 19, weight: .semibold))
                    .overlay(alignment: .topTrailing) {
                        Image(systemName: "sparkles").font(.system(size: 9)).offset(x: 7, y: -3)
                    }
                    .foregroundStyle(fill * height > 21 ? Color.black : Color.white)
                    .frame(width: 44, height: 44)
            }
            .overlay {
                if session.phase == .preparing { ProgressView().tint(.white).offset(x: -36) }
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
                if let notice {
                    Text(notice).font(.caption).foregroundStyle(.white)
                        .multilineTextAlignment(.trailing).frame(width: 195, alignment: .trailing)
                        .offset(x: -54).allowsHitTesting(false)
                }
            }
            .sensoryFeedback(.selection, trigger: expanded)
            .accessibilityElement(children: .ignore)
            .accessibilityIdentifier("lyrics-sing")
            .accessibilityAddTraits(.isButton)
            .accessibilityLabel(session.phase == .preparing ? Text("取消人声分离") : Text("随心唱"))
            .accessibilityValue(Text(notice ?? session.level.formatted(.percent.precision(.fractionLength(0)))))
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
                case .failed: inform("分离失败，已保留原曲")
                case .idle, .unavailable: reset()
                case .preparing: break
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
        case .unavailable: inform("仅支持有权使用的本地音乐")
        case .idle, .failed:
            lit = true
            notice = "正在分离，首次需下载约 84 MB 模型。轻点取消"
            session.prepare()
        case .preparing: session.cancel()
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
