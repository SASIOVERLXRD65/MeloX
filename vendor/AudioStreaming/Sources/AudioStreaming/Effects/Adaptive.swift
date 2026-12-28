import Foundation

public struct EmotionInput: Sendable {
  public let modelVersion: String
  public let confidence: Double
  public let label: String?
  public let valence, arousal: Double?
  public init(
    modelVersion: String, confidence: Double, label: String? = nil,
    valence: Double? = nil, arousal: Double? = nil
  ) {
    self.modelVersion = modelVersion
    self.confidence = confidence
    self.label = label
    self.valence = valence
    self.arousal = arousal
  }
}

public enum IntelligentSoundEngine {
  public static func decide(
    _ f: AudioFeatures, beatBPM: Double? = nil, genre: String? = nil,
    warmth: Double = 0, emotion: EmotionInput? = nil
  ) -> SoundParameters {
    let tag = genre?.lowercased() ?? ""
    func matches(_ names: String...) -> Bool { names.contains { tag.contains($0) } }
    let natural = matches("jazz", "r&b", "爵士", "古典", "classical")
    let classical = matches("古典", "classical")
    let rhythm = matches("hip hop", "hip-hop", "electro", "edm", "电子", "说唱")
    let rock = matches("rock", "摇滚")
    let fast = (beatBPM ?? f.bpm ?? 0) > 112
    let warm = min(1, max(-1, warmth))
    let weight = classical ? 0.18 : (natural ? 0.48 : 1)
    let low = (0.32 - f.low) * 2.5 + (rhythm ? 0.8 : 0) + warm * 0.7
    let clarity = min(1.4, f.mid * 1.6) * (f.centroid < 3000 ? 1 : 0.45)
    let air = min(0.8, 0.6 - f.high * 3) - (rock ? 0.75 : 0) - warm * 0.5
    let contour: [Double] = [
      low * 0.5, low, low * 0.7, -0.25, 0, clarity * 0.5, clarity, air * 0.7, air, air * 0.4,
    ]
    let eq = contour.map { min(2, max(-2, $0 * weight)) }
    let dense = f.peak < 2.8 * f.rms || f.rangeDB < 4 || f.loudnessDB > -10
    let compression = dense || natural ? 0 : min(0.22, f.rangeDB / 100)
    let bass = min(0.34, max(0, 0.35 - f.low)) * (rhythm || fast ? 1 : 0.55) * weight
    let width = classical ? 0 : max(0, min(0.18, f.correlation * 0.2)) * weight
    let room = fast || f.density > 3 ? 0 : 0.055 * weight
    let trim = -max(0, (eq.max() ?? 0) * 0.55 + bass * 2 + (f.peak > 0.94 ? 0.45 : 0))
    let base = SoundParameters(
      eq: eq, trim: trim, compression: compression, bass: bass,
      width: width, room: room, deess: min(0.4, f.high * 0.7))
    return blend(base, features: f, weight: weight, emotion: emotion)
  }
}

public actor AudioAnalysisCache {
  public static let shared = AudioAnalysisCache()
  public nonisolated let mood: MusicMoodAnalyzer
  private let defaults: UserDefaults
  private let key = "melox.features.v1"
  private var generation = 0
  private var entries: [String: AudioFeatures]
  init(suite: String? = nil) {
    let store = suite.flatMap { UserDefaults(suiteName: $0) } ?? .standard
    mood = MusicMoodAnalyzer(suite: suite)
    defaults = store
    entries =
      store.data(forKey: key).flatMap {
        try? JSONDecoder().decode([String: AudioFeatures].self, from: $0)
      } ?? [:]
  }
  public func read(_ id: String) -> (AudioFeatures?, Int) { (entries[id], generation) }
  public func insert(_ f: AudioFeatures, id: String, token: Int) {
    guard generation == token, !Task.isCancelled else { return }
    if entries.count >= 128, let first = entries.keys.first { entries.removeValue(forKey: first) }
    entries[id] = f
    defaults.set(try? JSONEncoder().encode(entries), forKey: key)
  }
  public func clear() async {
    generation += 1
    entries.removeAll()
    defaults.removeObject(forKey: key)
    await mood.clear()
  }
}
