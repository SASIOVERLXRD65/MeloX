import AudioStreaming
import SwiftUI

@MainActor @Observable
final class AudioEffectStateManager {
    static let shared = AudioEffectStateManager()
    private let decks = NSHashTable<AudioEqualizerProcessor>.weakObjects()
    var mode = SoundEffectPreset(rawValue: UserDefaults.standard.string(forKey: "effects.mode") ?? "")
        ?? (UserDefaults.standard.bool(forKey: "melox.equalizer.isEnabled") ? .custom : .original) {
        didSet { UserDefaults.standard.set(mode.rawValue, forKey: "effects.mode"); refresh() }
    }
    var strength = UserDefaults.standard.object(forKey: "effects.amount") as? Double ?? (UserDefaults.standard.bool(forKey: "melox.equalizer.isEnabled") ? 1.0 : 0.5) {
        didSet { UserDefaults.standard.set(strength, forKey: "effects.amount"); refresh() }
    }
    var compare = false { didSet { refresh() } }
    func register(_ deck: AudioEqualizerProcessor) { decks.add(deck) }
    func refresh() { for deck in decks.allObjects { deck.refresh() } }
}

struct AudioEffectCenterView: View {
    @Bindable var eq: AudioEqualizerPreferences
    @State private var state = AudioEffectStateManager.shared
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack {
                Image(systemName: "waveform")
                    .font(.largeTitle)
                    .symbolEffect(.variableColor.iterative, isActive: !reduceMotion && enabled)
                    .accessibilityHidden(true)
                VStack(alignment: .leading) {
                    Text(state.mode.rawValue).font(.title2.bold())
                    Text(enabled ? "音效已启用" : "原声旁路").font(.caption)
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding().modifier(EffectSurface())
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 105))]) {
                ForEach(SoundEffectPreset.allCases, id: \.self) { mode in
                    Button {
                        if mode == .custom { eq.isEnabled = true }
                        state.compare = false
                        state.mode = mode
                    } label: {
                        Text(mode.rawValue).frame(maxWidth: .infinity, minHeight: 36)
                    }
                    .buttonStyle(.bordered)
                    .tint(state.mode == mode ? Color.accentColor : Color.secondary)
                    .accessibilityAddTraits(state.mode == mode ? .isSelected : [])
                }
            }
            LabeledContent("强度", value: state.strength.formatted(.percent.precision(.fractionLength(0))))
            Slider(value: $state.strength, in: 0...1) { Text("音效强度") }
                .disabled(state.mode == .original)
            Toggle("A/B · 暂听原声", isOn: $state.compare).disabled(state.mode == .original)
            Button("恢复默认音效") {
                state.mode = .original
                state.compare = false
                state.strength = 0.5
            }
        }
        .onChange(of: eq.isEnabled) { _, enabled in
            if enabled { state.mode = .custom }
        }
        .animation(reduceMotion ? nil : .spring(duration: 0.3), value: state.mode)
        .sensoryFeedback(.selection, trigger: state.mode)
    }

    private var enabled: Bool {
        !state.compare && state.strength > 0 && state.mode != .original && (state.mode != .custom || eq.isEnabled)
    }
}

private struct EffectSurface: ViewModifier {
    @ViewBuilder func body(content: Content) -> some View {
        if #available(iOS 26, macOS 26, *) {
            content.glassEffect(.regular.tint(.accentColor.opacity(0.16)), in: .rect(cornerRadius: 20))
        } else {
            content.background(.thinMaterial, in: RoundedRectangle(cornerRadius: 20))
        }
    }
}
