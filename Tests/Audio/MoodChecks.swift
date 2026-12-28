import Foundation

private func makeCapture(rate: Int) -> DSPProcessingGraph {
  let graph = DSPProcessingGraph(rate: Double(rate), channels: 2)
  var pcm = [Float]()
  for i in 0..<(rate * 8) {
    let t = Double(i) / Double(rate)
    pcm.append(Float((0.25 + 0.05 * t) * sin(2 * .pi * 440 * t)))
    pcm.append(Float(0.5 * cos(2 * .pi * 1234 * t)))
  }
  precondition((try? graph.moodPatches()) == nil)
  pcm.withUnsafeMutableBytes { graph.capture($0.baseAddress, frames: rate * 8) }
  return graph
}

private func checkPreprocessing() throws -> DSPProcessingGraph {
  let graph = makeCapture(rate: 16000)
  let start = Date()
  let patches = try graph.moodPatches()
  print("16 kHz frontend seconds", Date().timeIntervalSince(start))
  precondition(patches.count == 3 && patches.allSatisfy { $0.count == 6144 })
  // Independent NumPy periodic-Hann/mel reference, patch offsets 0, 53760, 107520.
  for i in patches.indices {
    precondition(abs(patches[i][9] - [2.26183323, 2.77480015, 3.11217921][i]) < 0.0001)
    precondition(abs(patches[i][6090] - [0.58172399, 1.02787221, 1.33535457][i]) < 0.0001)
  }
  for rate in [8000, 11025, 22050, 24000, 32000] {
    let converted = try makeCapture(rate: rate).moodPatches()
    precondition(abs(converted[1][9] - patches[1][9]) < 0.01)
    precondition(abs(converted[2][6090] - patches[2][6090]) < 0.01)
  }
  for invalid in [Float.zero, .nan, .infinity] {
    let input = [Float](repeating: invalid, count: 256000)
    precondition(
      input.withUnsafeBufferPointer { (try? MoodFrontend.patches($0, rate: 16000)) == nil })
  }
  return graph
}

private func checkCache() async throws {
  let suite = "melox.test.mood." + UUID().uuidString
  defer { UserDefaults.standard.removePersistentDomain(forName: suite) }
  let version = MoodEvidence.version
  var cache = MoodScoreStore(suite: suite)
  let inconclusive = Array(repeating: Array(repeating: 0.0, count: 7), count: 3)
  var calls = 0
  for _ in 0..<2 {
    _ = try cache.scores(song: "a", version: version) {
      calls += 1
      return inconclusive
    }
  }
  precondition(calls == 1)
  precondition(MoodScoreStore(suite: suite).lookup(song: "a", version: version) == inconclusive)
  precondition(cache.lookup(song: "a", version: "other") == nil)
  precondition(cache.lookup(song: "b", version: version) == nil)
  _ = try cache.scores(song: nil, version: version) { inconclusive }
  precondition(cache.lookup(song: nil, version: version) == nil)
  do {
    _ = try cache.scores(song: "b", version: version) {
      throw MusicMoodAnalyzer.Failure.constrained
    }
    preconditionFailure("Resource error must propagate")
  } catch MusicMoodAnalyzer.Failure.constrained {}
  precondition(cache.lookup(song: "b", version: version) == nil)
  let cancelled = Task.detached { () -> Bool in
    var local = MoodScoreStore(suite: suite)
    do {
      _ = try local.scores(song: "b", version: version) {
        withUnsafeCurrentTask { $0?.cancel() }
        return inconclusive
      }
      return false
    } catch is CancellationError { return local.lookup(song: "b", version: version) == nil } catch {
      return false
    }
  }
  let discarded = await cancelled.value
  precondition(discarded)
  await AudioAnalysisCache(suite: suite).clear()
  precondition(MoodScoreStore(suite: suite).lookup(song: "a", version: version) == nil)
}

@MainActor private func checkFusion(_ features: AudioFeatures) {
  // Contract inputs exercise decision boundaries only. They are not classification results.
  let base = IntelligentSoundEngine.decide(features)
  for rejected in [
    EmotionInput(modelVersion: MoodEvidence.version, confidence: 0.59, valence: 1, arousal: 1),
    EmotionInput(modelVersion: "obsolete", confidence: 1, valence: 1, arousal: 1),
    EmotionInput(modelVersion: MoodEvidence.version, confidence: 1, valence: .nan, arousal: 0),
    EmotionInput(modelVersion: MoodEvidence.version, confidence: 1, valence: 0, arousal: -2),
  ] {
    precondition(IntelligentSoundEngine.decide(features, emotion: rejected) == base)
  }
  let weak = [0.95, 0.002, 0, 0, 0, 0, 0]
  let ambiguous = [0.9, 0.1, 0.099, 0, 0, 0, 0]
  let nonMusic = [0.1, 0.5, 0.1, 0, 0, 0, 0]
  for row in [weak, ambiguous, nonMusic, [Double.nan], []] {
    precondition(MoodEvidence.resolve([row, row, row]) == nil)
  }
  let labels = ["愉悦", "悲伤", "温柔", "激昂", "愤怒", "惊悚"]
  let graph = DSPProcessingGraph(rate: 48000, channels: 1)
  var last: Float = 0
  var steady = [Float]()
  for (k, label) in labels.enumerated() {
    var row = [0.96, 0.0, 0, 0, 0, 0, 0]
    row[k + 1] = 0.09
    let evidence = MoodEvidence.resolve([row, row, weak])
    precondition(evidence?.label == label)
    let tuned = IntelligentSoundEngine.decide(features, emotion: evidence)
    precondition(tuned != base && tuned.trim <= base.trim && tuned.compression == base.compression)
    precondition(zip(tuned.eq, base.eq).allSatisfy { abs($0) <= 2 && abs($0 - $1) <= 0.531 })
    graph.apply(tuned, strength: 1)
    var samples = (0..<48000).map { Float(0.42 * sin(Double($0) * 2 * .pi * 4000 / 48000)) }
    samples.withUnsafeMutableBytes { graph.render($0.baseAddress, frames: 48000) }
    precondition(samples.allSatisfy { $0.isFinite && abs($0) < 1 })
    precondition(abs(samples[0] - last) < 0.32)
    last = samples.last!
    steady.append(samples[47991])
  }
  precondition(steady.max()! - steady.min()! > 0.0001)
  print("Mood contract, bounded rendering, low-evidence and invalid-output fallback passed")
}

func runMoodChecks(features: AudioFeatures) async throws {
  let graph = try await Task.detached(priority: .utility) { try checkPreprocessing() }.value
  try await checkCache()
  await checkFusion(features)
  let missing = MusicMoodAnalyzer(suite: nil, url: nil)
  let available = await missing.prepare()
  precondition(!available)
  do {
    _ = try await missing.analyze(graph, songKey: nil)
    preconditionFailure("Missing model")
  } catch MusicMoodAnalyzer.Failure.unavailable {}
  let cancelled = Task.detached {
    withUnsafeCurrentTask { $0?.cancel() }
    return try graph.moodPatches()
  }
  do {
    _ = try await cancelled.value
    preconditionFailure("Preprocessing survived cancellation")
  } catch is CancellationError {}
  print("Preprocessing, cache identity/version, cancellation, missing model passed")

  #if canImport(CoreML)
    let suite = "melox.test.coreml." + UUID().uuidString
    defer { UserDefaults.standard.removePersistentDomain(forName: suite) }
    let url = URL(fileURLWithPath: CommandLine.arguments[1])
    let analyzer = MusicMoodAnalyzer(suite: suite, url: url)
    let loaded = await analyzer.prepare()
    precondition(loaded, "Core ML model unavailable or interface/version mismatch")
    let windows = try graph.moodPatches()
    let start = Date()
    let scores = try await analyzer.predict(windows)
    print("Core ML CPU three-window prediction seconds", Date().timeIntervalSince(start))
    precondition(MoodEvidence.valid(scores))
    // Original LiteRT output for the two-tone input. Check all seven outputs.
    let expected = [0.008615, 6.54e-7, 3.644e-5, 5.414e-5, 3.401e-6, 2.487e-13, 3.878e-7]
    for (actual, reference) in zip(scores[0], expected) {
      precondition(abs(actual - reference) < max(2e-7, 0.04 * reference))
    }
    let decision = try await analyzer.analyze(graph, songKey: "test")
    precondition(decision == nil)
    let waiting = DSPProcessingGraph(rate: 16000, channels: 2)
    let request = Task { try await analyzer.analyze(waiting, songKey: "next") }
    try await Task.sleep(nanoseconds: 50_000_000)
    request.cancel()
    do {
      _ = try await request.value
      preconditionFailure("Stale deck was not cancelled")
    } catch is CancellationError {}
    print("Core ML inference, non-music fallback and track cancellation passed")
  #else
    print("Core ML runtime unavailable on this host")
  #endif
}
