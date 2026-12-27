import SwiftUI

/// A primitive style replaces Button's built-in tap recognizer. Exactly one
/// branch wins, including when the sheet appears before the finger lifts.
struct ShufflePressStyle: PrimitiveButtonStyle {
    let configure: () -> Void

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .gesture(
                LongPressGesture(minimumDuration: 0.5, maximumDistance: 12)
                    .exclusively(before: TapGesture())
                    .onEnded { result in
                        switch result {
                        case .first: configure()
                        case .second: configuration.trigger()
                        }
                    }
            )
            .accessibilityAction { configuration.trigger() }
    }
}

struct ShufflePreferencesSheet: View {
    @Environment(AppSettings.self) private var settings
    @Environment(PlayerStore.self) private var player
    @Environment(\.dismiss) private var dismiss
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var draft: ShufflePreferences
    @State private var accentRGB = ArtworkAccentColorProvider.fallback

    init(preferences: ShufflePreferences) {
        _draft = State(initialValue: preferences)
    }

    private var artworkURL: URL? { player.currentSong?.album?.artworkURL }
    private var accent: Color {
        Color(red: accentRGB.x, green: accentRGB.y, blue: accentRGB.z)
    }

    var body: some View {
        ViewThatFits(in: .vertical) {
            controls.fixedSize(horizontal: false, vertical: true)
            ScrollView { controls }
        }
        .padding(.horizontal, 20)
        .padding(.vertical, 24)
        .frame(maxWidth: 500)
        .presentationDetents([.height(510), .large])
        .preferredColorScheme(settings.appearance.preferredColorScheme)
        .presentationDragIndicator(.visible)
        .presentationCornerRadius(34)
        .presentationBackground {
            ZStack {
                Rectangle().fill(.regularMaterial)
                LinearGradient(
                    colors: [accent.opacity(0.32), accent.opacity(0.08)],
                    startPoint: .topLeading, endPoint: .bottomTrailing
                )
            }
        }
        .task(id: artworkURL) {
            let color = await ArtworkAccentColorProvider.shared.accentColor(for: artworkURL)
            guard !Task.isCancelled else { return }
            withAnimation(reduceMotion ? nil : .easeInOut(duration: 0.4)) {
                accentRGB = color
            }
        }
    }

    private var controls: some View {
        VStack(spacing: 18) {
            Text("ui.shuffle.title")
                .font(.title2.bold())
                .accessibilityAddTraits(.isHeader)
            Picker("ui.shuffle.title", selection: $draft.strategy) {
                Text("ui.shuffle.pure").tag(ShufflePreferences.Strategy.pure)
                Text("ui.shuffle.balanced").tag(ShufflePreferences.Strategy.balanced)
                Text("ui.shuffle.custom").tag(ShufflePreferences.Strategy.custom)
            }
            .pickerStyle(.segmented)

            Group {
                if draft.strategy == .custom {
                    ShufflePreferencePad(draft: $draft, accent: accent)
                } else {
                    VStack(spacing: 18) {
                        Image(systemName: draft.strategy == .pure ? "shuffle" : "sparkles")
                            .font(.system(size: 38, weight: .medium))
                            .frame(width: 84, height: 84)
                            .glassEffect(.regular.tint(accent.opacity(0.24)), in: .circle)
                            .contentTransition(.symbolEffect(.replace))
                        Text(draft.strategy == .pure
                             ? L10n.string("ui.shuffle.pure_detail")
                             : L10n.string("ui.shuffle.balanced_detail"))
                            .multilineTextAlignment(.center)
                            .foregroundStyle(.secondary)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                }
            }
            .frame(minHeight: 242)
            .animation(reduceMotion ? nil : .smooth(duration: 0.25), value: draft.strategy)

            HStack(spacing: 16) {
                Button("ui.common.cancel", role: .cancel) { dismiss() }
                    .buttonStyle(.glass)
                    .accessibilityIdentifier("shuffle-cancel")
                Button {
                    withAnimation(reduceMotion ? nil : .smooth(duration: 0.3)) {
                        player.applyShufflePreferences(draft)
                    }
                    dismiss()
                } label: {
                    Text("ui.shuffle.apply")
                        .fontWeight(.semibold)
                        .frame(maxWidth: .infinity)
                }
                .buttonStyle(.glassProminent)
                .accessibilityIdentifier("shuffle-apply")
            }
            .controlSize(.large)
        }
    }
}

private struct ShufflePreferencePad: View {
    @Binding var draft: ShufflePreferences
    let accent: Color

    var body: some View {
        VStack(spacing: 8) {
            Text("ui.shuffle.variety")
            HStack(spacing: 8) {
                Text("ui.shuffle.rare")
                GeometryReader { proxy in
                    let width = max(1, proxy.size.width - 40)
                    let height = max(1, proxy.size.height - 40)
                    ZStack {
                        Path { path in
                            path.move(to: CGPoint(x: 20, y: proxy.size.height / 2))
                            path.addLine(to: CGPoint(x: width + 20, y: proxy.size.height / 2))
                            path.move(to: CGPoint(x: proxy.size.width / 2, y: 20))
                            path.addLine(to: CGPoint(x: proxy.size.width / 2, y: height + 20))
                        }
                        .stroke(.primary.opacity(0.35), style: StrokeStyle(dash: [5, 5]))
                        Circle()
                            .fill(accent)
                            .overlay(Circle().stroke(.white, lineWidth: 3))
                            .shadow(color: .black.opacity(0.25), radius: 3, y: 1)
                            .frame(width: 22, height: 22)
                            .padding(9)
                            .background(accent.opacity(0.25), in: .circle)
                            .position(
                                x: 20 + width * draft.frequency,
                                y: 20 + height * draft.similarity
                            )
                    }
                    .frame(width: proxy.size.width, height: proxy.size.height)
                    .background(.primary.opacity(0.07), in: .rect(cornerRadius: 20))
                    .contentShape(.rect)
                    .highPriorityGesture(
                        DragGesture(minimumDistance: 0)
                            .onChanged { value in
                                draft.frequency = min(1, max(0, (value.location.x - 20) / width))
                                draft.similarity = min(1, max(0, (value.location.y - 20) / height))
                            }
                    )
                }
                .frame(minWidth: 110)
                .frame(height: 190)
                Text("ui.shuffle.often")
            }
            Text("ui.shuffle.similar")
        }
        .font(.subheadline.weight(.medium))
        .multilineTextAlignment(.center)
        .accessibilityRepresentation {
            VStack {
                Slider(value: $draft.frequency, in: 0...1, step: 0.05) {
                    Text("ui.shuffle.frequency")
                }
                Slider(value: $draft.similarity, in: 0...1, step: 0.05) {
                    Text("ui.shuffle.similarity")
                }
            }
        }
    }
}
