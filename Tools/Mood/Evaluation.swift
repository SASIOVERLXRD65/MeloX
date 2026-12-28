// Offline measurement only. The app never stores PCM, patches or raw model input on disk.
import Foundation

@main struct Evaluation {
  @MainActor static func main() throws {
    let args = CommandLine.arguments
    let input = try Data(contentsOf: URL(fileURLWithPath: args[1]))
    let frames = 44100 * 8
    precondition(input.count == frames * 8)
    var pcm = Array(repeating: Float(0), count: 2 * frames)
    _ = pcm.withUnsafeMutableBytes { input.copyBytes(to: $0) }
    let graph = DSPProcessingGraph(rate: 44100, channels: 2)
    pcm.withUnsafeMutableBytes { graph.capture($0.baseAddress, frames: frames) }
    if args.count == 3 {
      let start = Date()
      let values = try graph.moodPatches().flatMap { $0 }
      let duration = Date().timeIntervalSince(start)
      try values.withUnsafeBytes { try Data($0).write(to: URL(fileURLWithPath: args[2])) }
      print("frontend_ms", duration * 1000, terminator: " ")
      return
    }
    let scores = try JSONDecoder().decode(
      [[Double]].self, from: Data(contentsOf: URL(fileURLWithPath: args[3])))
    let evidence = MoodEvidence.resolve(scores)
    guard let features = graph.analyze() else { fatalError("No phase 2 features") }
    func output(_ mood: EmotionInput?) -> [Float] {
      let dsp = DSPProcessingGraph(rate: 44100, channels: 2)
      dsp.apply(IntelligentSoundEngine.decide(features, emotion: mood), strength: 0.5)
      var audio = pcm
      audio.withUnsafeMutableBytes { dsp.render($0.baseAddress, frames: frames) }
      return audio
    }
    let baseline = output(nil)
    let tuned = output(evidence)
    let delta =
      zip(baseline, tuned).reduce(0.0) { $0 + Double(abs($1.0 - $1.1)) } / Double(tuned.count)
    precondition(tuned.allSatisfy { $0.isFinite && abs($0) <= 1 })
    precondition(evidence == nil ? delta == 0 : delta > 0)
    print(
      "classification", evidence?.label ?? "abstain", "mean_delta", delta, "peak",
      tuned.map(abs).max()!)
  }
}
