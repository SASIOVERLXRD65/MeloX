import Foundation

@MainActor func checkSignal() {
  let start = Date()
  for rate in [44100.0, 48000, 96000, 192000] {
    var source = [Float]()
    for i in 0..<Int(rate) {
      let t = Double(i) * 2 * .pi / rate
      let low = 0.45 * sin(62 * t)
      source.append(Float(low + 0.55 * sin(2000 * t)))
      source.append(Float(low + 0.55 * sin(7300 * t)))
    }
    for mode in SoundEffectPreset.allCases where mode != .intelligent {
      let graph = DSPProcessingGraph(rate: rate, channels: 2)
      let params = mode.parameters(eq: Array(repeating: 12, count: 10), trim: 6)
      graph.apply(params, strength: 1)
      var samples = source
      samples.withUnsafeMutableBytes { graph.render($0.baseAddress, frames: Int(rate)) }
      let peak = samples.map(abs).max()!
      precondition(samples.allSatisfy { $0.isFinite } && peak <= 1)
      let delta =
        zip(samples, source).reduce(0.0) { $0 + Double(abs($1.0 - $1.1)) } / Double(samples.count)
      if rate == 44100 { print(mode.rawValue, delta, peak) }
      precondition(mode == .original ? samples == source : delta > 0.00001)
      graph.apply(params, strength: 0)
      samples.withUnsafeMutableBytes { graph.render($0.baseAddress, frames: Int(rate)) }
      samples = source
      samples.withUnsafeMutableBytes { graph.render($0.baseAddress, frames: Int(rate)) }
      precondition(samples == source)
    }
  }
  let mono = DSPProcessingGraph(rate: 44100, channels: 1)
  var previous: Float = 0.1
  for mode in SoundEffectPreset.allCases where mode != .intelligent {
    mono.apply(mode.parameters(eq: Array(repeating: 1, count: 10), trim: 1), strength: 0.5)
    var samples = Array(repeating: Float(0.1), count: 8192)
    samples.withUnsafeMutableBytes { mono.render($0.baseAddress, frames: 8192) }
    precondition(abs(samples[0] - previous) < 0.003)
    previous = samples.last!
  }
  print("Signal tests passed", Date().timeIntervalSince(start))
}
checkSignal()

func measure(_ hz: Double) -> AudioFeatures {
  let graph = DSPProcessingGraph(rate: 48000, channels: 2)
  var pcm = [Float]()
  for i in 0..<384000 {
    let pulse = i % 24000 < 3600 ? 0.85 : 0.09
    let value = Float(pulse * sin(2 * .pi * hz * Double(i) / 48000))
    pcm.append(value)
    pcm.append(value)
  }
  precondition(graph.analyze() == nil)
  pcm.withUnsafeMutableBytes { graph.capture($0.baseAddress, frames: 384000) }
  return graph.analyze()!
}
let low = measure(95)
let high = measure(6000)
print("Measured", low.centroid, high.centroid, low.bpm as Any, low.rangeDB)
precondition(low.low > 0.98 && high.high > 0.98 && low.correlation > 0.99)
precondition(abs((low.bpm ?? 0) - 120) < 3 && !low.beats.isEmpty)
let a = IntelligentSoundEngine.decide(low)
let b = IntelligentSoundEngine.decide(high)
precondition(a != b && a.eq.count == 10 && b.eq.count == 10)
precondition(a == IntelligentSoundEngine.decide(low, emotion: nil))
let absent = EmotionInput(modelVersion: "", confidence: 0)
precondition(a == IntelligentSoundEngine.decide(low, emotion: absent))
precondition(IntelligentSoundEngine.decide(low, genre: "classical").compression == 0)
let suite = "test." + UUID().uuidString
let cache = AudioAnalysisCache(suite: suite)
let (miss, token) = await cache.read("id")
precondition(miss == nil)
await cache.insert(low, id: "id", token: token)
let (hit, _) = await AudioAnalysisCache(suite: suite).read("id")
precondition(hit == low)
await cache.clear()
await cache.insert(high, id: "id", token: token)
let (stale, _) = await cache.read("id")
precondition(stale == nil)
print("Analysis, fallback, cache persistence and cancellation passed")

// Exercise the same apply/render boundary used by the two playback decks.
@MainActor func compareOutputs(_ first: SoundParameters, _ second: SoundParameters) {
  let graph = DSPProcessingGraph(rate: 48000, channels: 2)
  var signal = [Float]()
  for i in 0..<48000 {
    let t = Double(i) * 2 * .pi / 48000
    signal.append(Float(0.3 * sin(100 * t)))
    signal.append(Float(0.3 * cos(3000 * t)))
  }
  func process(_ parameters: SoundParameters) -> [Float] {
    graph.apply(parameters, strength: 0.5)
    var output = signal
    output.withUnsafeMutableBytes { graph.render($0.baseAddress, frames: 48000) }
    precondition(output.allSatisfy { $0.isFinite && abs($0) <= 1 })
    return Array(output.suffix(24000))
  }
  let left = process(first)
  let right = process(second)
  let difference = zip(left, right).reduce(0.0) { $0 + Double(abs($1.0 - $1.1)) }
  print("Adaptive mean output difference", difference / Double(left.count))
  precondition((0.001...0.10).contains(difference / Double(left.count)))
}
compareOutputs(a, b)
