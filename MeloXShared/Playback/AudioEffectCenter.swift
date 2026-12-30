import AudioStreaming
import SwiftUI

@MainActor @Observable
final class AudioEffectStateManager {
  static let shared = AudioEffectStateManager()
  private var revision = 0
  private let decks = NSHashTable<AudioEqualizerProcessor>.weakObjects()
  var mode =
    SoundEffectPreset(rawValue: UserDefaults.standard.string(forKey: "effects.mode") ?? "")
    ?? (UserDefaults.standard.bool(forKey: "melox.equalizer.isEnabled") ? .custom : .original)
  {
    didSet {
      UserDefaults.standard.set(mode.rawValue, forKey: "effects.mode")
      if mode == .intelligent && moodEnabled { checkMoodModel() }
      refresh()
    }
  }
  var strength =
    UserDefaults.standard.object(forKey: "effects.amount") as? Double
    ?? (UserDefaults.standard.bool(forKey: "melox.equalizer.isEnabled") ? 1.0 : 0.5)
  {
    didSet {
      UserDefaults.standard.set(strength, forKey: "effects.amount")
      refresh()
    }
  }
  var compare = false { didSet { refresh() } }
  private(set) var moodAvailable = false
  private(set) var checkingModel = false
  var moodEnabled = UserDefaults.standard.bool(forKey: "effects.mood.enabled") {
    didSet {
      UserDefaults.standard.set(moodEnabled, forKey: "effects.mood.enabled")
      if mode == .intelligent && moodEnabled { checkMoodModel() }
      refresh()
    }
  }

  func usesEqualizer(_ eq: AudioEqualizerPreferences) -> Bool {
    mode == .custom && eq.isEnabled
  }

  func select(
    _ preset: SoundEffectPreset, eq: AudioEqualizerPreferences, applyEqualizer: () -> Void
  ) {
    if preset == .custom {
      eq.isEnabled = true
      // The player caches the configuration separately from the saved curve.
      applyEqualizer()
    }
    if compare { compare = false }
    mode = preset
  }

  func resetEffects() {
    mode = .original
    compare = false
    strength = 0.5
    warmth = 0
    moodEnabled = false
  }

  func checkMoodModel() {
    guard !checkingModel, !moodAvailable else { return }
    checkingModel = true
    Task(priority: .utility) {
      moodAvailable = await AudioAnalysisCache.shared.mood.prepare()
      checkingModel = false
      if moodAvailable && moodEnabled { refresh() }
    }
  }

  func register(_ deck: AudioEqualizerProcessor) {
    decks.add(deck)
    if mode == .intelligent && moodEnabled { checkMoodModel() }
    revision += 1
  }
  var warmth = UserDefaults.standard.double(forKey: "effects.warmth") {
    didSet {
      UserDefaults.standard.set(warmth, forKey: "effects.warmth")
      refresh()
    }
  }
  func deck(_ id: Int?) -> AdaptiveDeck? {
    _ = revision
    guard let id else { return nil }
    return decks.allObjects.first { $0.adaptive.songID == id }?.adaptive
  }
  func useBeat(_ bpm: Double, id: Int) {
    deck(id)?.useBeat(bpm)
    refresh()
  }
  func refresh() { for deck in decks.allObjects { deck.refresh() } }
}

struct AudioEffectCenterView: View {
  let songID: Int?
  @Bindable var eq: AudioEqualizerPreferences
  var applyEqualizer: () -> Void = {}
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
      #if os(macOS)
      if state.mode == .intelligent { intelligentControls }
      #endif
      LazyVGrid(columns: [GridItem(.adaptive(minimum: 105))]) {
        ForEach(presets, id: \.self) { mode in
          Button {
            state.select(mode, eq: eq, applyEqualizer: applyEqualizer)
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
      #if os(iOS)
      if state.mode == .intelligent { intelligentControls }
      #endif
      Button("恢复默认音效") { state.resetEffects() }
        .buttonStyle(.borderless)
      #if os(iOS)
      if state.mode == .intelligent {
        DisclosureGroup("高级选项") { moodOptions }
      }
      #else
      if state.mode == .intelligent && state.moodAvailable {
        DisclosureGroup("实验性功能") { moodOptions }
      }
      #endif
    }
    #if os(macOS)
    .onChange(of: eq.isEnabled) { _, enabled in
      if enabled { state.mode = .custom }
    }
    #endif
    .animation(reduceMotion ? nil : .spring(duration: 0.3), value: state.mode)
    .sensoryFeedback(.selection, trigger: state.mode)
  }

  @ViewBuilder private var intelligentControls: some View {
    let deck = state.deck(songID)
    Text(deck?.status ?? "等待播放").font(.subheadline)
      .task {
        #if os(iOS)
        guard state.moodEnabled else { return }
        #endif
        state.checkMoodModel()
      }
    if let f = deck?.features {
      if let bpm = deck?.beatBPM ?? f.bpm {
        Text("\(Int(bpm.rounded())) BPM · \(deck?.beatBPM == nil ? "节奏估计" : "BeatNet")")
      }
      Text("低 / 中 / 高频占比  \(Int(f.low*100)) / \(Int(f.mid*100)) / \(Int(f.high*100))%")
      Text("动态范围 \(Int(f.rangeDB)) dB · 频谱质心 \(Int(f.centroid)) Hz")
    }
    Slider(value: $state.warmth, in: -1...1) { Text("温暖度") }
    Button("清理歌曲分析缓存") { Task { await AudioAnalysisCache.shared.clear() } }
      .buttonStyle(.borderless)
  }

  @ViewBuilder private var moodOptions: some View {
    Toggle(isOn: $state.moodEnabled) {
      Label("AI 情绪调音", systemImage: "waveform.badge.magnifyingglass")
    }
    .accessibilityIdentifier("effects-mood-toggle")
    if state.moodEnabled {
      Group {
        if state.checkingModel {
          Text("正在准备本机模型…")
        } else if state.moodAvailable {
          Text(state.deck(songID)?.moodStatus ?? "等待播放 · 仅在本机分析")
        } else {
          Text("情绪分析暂不可用，沿用智能音效")
        }
      }
      .font(.footnote)
      .foregroundStyle(.secondary)
    }
  }

  private var presets: [SoundEffectPreset] {
    #if os(iOS)
    [.original, .custom] + SoundEffectPreset.allCases.filter {
      $0 != .original && $0 != .custom && $0 != .intelligent
    } + [.intelligent]
    #else
    SoundEffectPreset.allCases
    #endif
  }

  private var enabled: Bool {
    state.deck(songID)?.supported == true
      && (state.mode != .intelligent || state.deck(songID)?.features != nil) && !state.compare
      && state.strength > 0 && state.mode != .original && (state.mode != .custom || eq.isEnabled)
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
