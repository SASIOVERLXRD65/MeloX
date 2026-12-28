import Foundation

@MainActor func checkSignal() {
    let start = Date()
    for rate in [44100.0,48000,96000,192000] {
        var source = [Float]()
        for i in 0..<Int(rate) {
            let t = Double(i) * 2 * .pi / rate
            let low = 0.45 * sin(62 * t)
            source.append(Float(low + 0.55 * sin(2000 * t)))
            source.append(Float(low + 0.55 * sin(7300 * t)))
        }
        for mode in SoundEffectPreset.allCases {
            let graph = DSPProcessingGraph(rate: rate, channels: 2)
            let params = mode.parameters(eq: Array(repeating: 12, count: 10), trim: 6)
            graph.apply(params, strength: 1)
            var samples = source
            samples.withUnsafeMutableBytes { graph.render($0.baseAddress, frames: Int(rate)) }
            let peak = samples.map(abs).max()!
            precondition(samples.allSatisfy { $0.isFinite } && peak <= 1)
            let delta = zip(samples,source).reduce(0.0) { $0 + Double(abs($1.0-$1.1)) } / Double(samples.count)
            if rate == 44100 { print(mode.rawValue,delta,peak) }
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
    for mode in SoundEffectPreset.allCases {
        mono.apply(mode.parameters(eq: Array(repeating: 1, count: 10), trim: 1), strength: 0.5)
        var samples = Array(repeating: Float(0.1), count: 8192)
        samples.withUnsafeMutableBytes { mono.render($0.baseAddress, frames: 8192) }
        precondition(abs(samples[0] - previous) < 0.003)
        previous = samples.last!
    }
    print("Signal tests passed", Date().timeIntervalSince(start))
}
checkSignal()
