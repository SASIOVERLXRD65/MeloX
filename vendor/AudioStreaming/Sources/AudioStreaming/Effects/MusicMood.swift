import Foundation

#if canImport(CoreML)
  import CoreML
#endif

/// YAMNet scores are independent sigmoid outputs, not calibrated mood probabilities.
enum MoodEvidence {
  static let version = "yamnet-v1-141fba1c-melox-1"
  static let minimumConfidence = 0.6

  // AudioSet 271...276. These are engineering coordinates for subtle DSP adjustments,
  // not additional classes or valence/arousal ground truth.
  private static let axes: [(String, Double, Double)] = [
    ("愉悦", 0.8, 0.35), ("悲伤", -0.7, -0.45), ("温柔", 0.55, -0.65),
    ("激昂", 0.5, 0.9), ("愤怒", -0.65, 0.85), ("惊悚", -0.85, 0.5),
  ]

  static func valid(_ rows: [[Double]]) -> Bool {
    rows.count == 3
      && rows.allSatisfy {
        $0.count == 7 && $0.allSatisfy { $0.isFinite && (0...1).contains($0) }
      }
  }

  static func resolve(_ rows: [[Double]]) -> EmotionInput? {
    guard valid(rows) else { return nil }
    let musical = rows.filter { $0[0] >= 0.6 }
    guard musical.count >= 2 else { return nil }
    let means = axes.indices.map { i in
      musical.reduce(0.0) { $0 + $1[i + 1] } / Double(musical.count)
    }
    let ranking = means.indices.sorted { means[$0] > means[$1] }
    let best = ranking[0]
    let peak = means[best]
    guard peak >= 0.015 else { return nil }
    let separation = (peak - means[ranking[1]]) / peak
    let votes = musical.filter { row in
      row[best + 1] >= 0.01 && row[best + 1] == row.dropFirst().max()
    }.count
    guard votes >= 2, separation >= 0.2 else { return nil }
    let agreement = Double(votes) / 3
    let confidence = 0.45 * agreement + 0.3 * separation + 0.25 * min(1, peak / 0.05)
    guard confidence >= minimumConfidence else { return nil }
    let total = means.reduce(0, +)
    var valence = 0.0
    var arousal = 0.0
    for i in axes.indices {
      valence += means[i] / total * axes[i].1
      arousal += means[i] / total * axes[i].2
    }
    return EmotionInput(
      modelVersion: version, confidence: confidence, label: axes[best].0,
      valence: valence, arousal: arousal)
  }
}

extension IntelligentSoundEngine {
  static func blend(
    _ base: SoundParameters, features: AudioFeatures, weight: Double,
    emotion: EmotionInput?
  ) -> SoundParameters {
    guard let e = emotion, e.modelVersion == MoodEvidence.version,
      (MoodEvidence.minimumConfidence...1).contains(e.confidence),
      let v = e.valence, let a = e.arousal, (-1...1).contains(v), (-1...1).contains(a)
    else { return base }
    let influence = e.confidence * weight
    // Preserve the original dynamics and stereo restrictions, and avoid lifting bright masters.
    let body = -0.38 * a * (1 - min(1, features.low)) * influence
    let air = (0.35 * v + 0.18 * a) * (1 - min(1, 3 * features.high)) * influence
    let delta = [0.0, body * 0.5, body, body * 0.7, 0, 0, air * 0.4, air, air * 0.5, 0]
    var result = base
    for i in delta.indices {
      result.eq[i] = min(2, max(-2, base.eq[i] + delta[i]))
    }
    result.bass = min(0.34, base.bass * (1 + 0.15 * a * influence))
    result.width = min(0.18, base.width * (1 + 0.12 * v * influence))
    result.room = min(0.065, base.room * (1 - 0.16 * a * influence))
    result.trim -= max(0, body, air) * 0.55 + max(0, result.bass - base.bass) * 2
    return result
  }
}

/// Actor-confined store. An inconclusive prediction is also a cache hit.
/// Only seven scores per window are retained, never samples or file paths.
struct MoodScoreStore {
  private let defaults: UserDefaults
  private let key = "melox.mood.scores.v1"
  private var entries: [String: [[Double]]]
  init(suite: String?) {
    let store = suite.flatMap { UserDefaults(suiteName: $0) } ?? .standard
    defaults = store
    entries =
      store.data(forKey: key).flatMap {
        try? JSONDecoder().decode([String: [[Double]]].self, from: $0)
      } ?? [:]
  }
  func lookup(song: String?, version: String) -> [[Double]]? {
    guard let song, let cached = entries[version + ":" + song], MoodEvidence.valid(cached) else {
      return nil
    }
    return cached
  }
  mutating func scores(
    song: String?, version: String,
    predict: () throws -> [[Double]]
  ) throws -> [[Double]] {
    try Task.checkCancellation()
    let id = song.map { version + ":" + $0 }
    if let cached = lookup(song: song, version: version) { return cached }
    let rows = try predict()
    try Task.checkCancellation()
    guard MoodEvidence.valid(rows) else { throw MusicMoodAnalyzer.Failure.invalidOutput }
    if let id {
      if entries.count >= 128, let victim = entries.keys.first {
        entries.removeValue(forKey: victim)
      }
      entries[id] = rows
      defaults.set(try JSONEncoder().encode(entries), forKey: key)
    }
    return rows
  }
  mutating func clear() {
    entries.removeAll()
    defaults.removeObject(forKey: key)
  }
}

/// Serializes the single model and both decks' predictions away from the audio and UI threads.
public actor MusicMoodAnalyzer {
  enum Failure: Error { case unavailable, invalidOutput, constrained }
  private var store: MoodScoreStore
  private var generation = 0
  private let url: URL?
  #if canImport(CoreML)
    private var model: MLModel?
  #endif

  init(
    suite: String?,
    url: URL? = Bundle.main.url(forResource: "MeloXMoodNet", withExtension: "mlmodelc")
  ) {
    store = MoodScoreStore(suite: suite)
    self.url = url
  }

  static var hasCapacity: Bool {
    #if os(macOS) || os(iOS)
      let process = ProcessInfo.processInfo
      return !process.isLowPowerModeEnabled
        && process.thermalState.rawValue < ProcessInfo.ThermalState.serious.rawValue
    #else
      return true
    #endif
  }

  public func prepare() -> Bool {
    #if canImport(CoreML)
      guard Self.hasCapacity, !Task.isCancelled, let url else { return false }
      if model != nil { return true }
      let config = MLModelConfiguration()
      config.computeUnits = .cpuOnly
      guard let candidate = try? MLModel(contentsOf: url, configuration: config) else {
        return false
      }
      let description = candidate.modelDescription
      guard description.metadata[.versionString] as? String == MoodEvidence.version,
        let input = description.inputDescriptionsByName["logMel"]?.multiArrayConstraint,
        input.dataType == .float32, input.shape.map({ $0.intValue }) == [1, 96, 64],
        let output = description.outputDescriptionsByName["scores"]?.multiArrayConstraint,
        output.dataType == .float32, output.shape.map({ $0.intValue }) == [7]
      else { return false }
      model = candidate
      return true
    #else
      return false
    #endif
  }

  func predict(_ patches: [[Float]]) throws -> [[Double]] {
    #if canImport(CoreML)
      guard let model else { throw Failure.unavailable }
      return try patches.map { patch in
        try Task.checkCancellation()
        guard Self.hasCapacity else { throw Failure.constrained }
        guard patch.count == 96 * 64, patch.allSatisfy({ $0.isFinite }) else {
          throw Failure.invalidOutput
        }
        let mel = try MLMultiArray(shape: [1, 96, 64], dataType: .float32)
        if #available(iOS 15.4, macOS 12.3, *) {
          try mel.withUnsafeMutableBufferPointer(ofType: Float.self) { buffer, strides in
            guard buffer.count >= patch.count, strides.last == 1, strides[1] == 64 else {
              throw Failure.invalidOutput
            }
            _ = buffer.update(from: patch)
          }
        } else {
          for i in patch.indices { mel[i] = NSNumber(value: patch[i]) }
        }
        let inputs = try MLDictionaryFeatureProvider(dictionary: [
          "logMel": MLFeatureValue(multiArray: mel)
        ])
        let output = try model.prediction(from: inputs)
        guard let scores = output.featureValue(for: "scores")?.multiArrayValue, scores.count == 7
        else { throw Failure.invalidOutput }
        return (0..<7).map { scores[$0].doubleValue }
      }
    #else
      throw Failure.unavailable
    #endif
  }

  public func analyze(_ graph: DSPProcessingGraph, songKey: String?) async throws -> EmotionInput? {
    try Task.checkCancellation()
    guard prepare(), graph.supported else { throw Failure.unavailable }
    if let cached = store.lookup(song: songKey, version: MoodEvidence.version) {
      return MoodEvidence.resolve(cached)
    }
    let token = generation
    while !graph.ready {
      try await Task.sleep(nanoseconds: 2_000_000_000)
      guard token == generation else { throw CancellationError() }
    }
    try Task.checkCancellation()
    guard Self.hasCapacity else { throw Failure.constrained }
    // No suspension between cache read, inference and insertion. Reentrant callers
    // for the same track therefore never run the classifier twice.
    let rows = try store.scores(song: songKey, version: MoodEvidence.version) {
      try predict(graph.moodPatches())
    }
    return MoodEvidence.resolve(rows)
  }

  func clear() {
    generation &+= 1
    store.clear()
  }
}
