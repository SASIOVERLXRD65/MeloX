import Foundation
import MeloDSP

extension DSPProcessingGraph {
  /// Call from the analysis task only. mx_samples publishes an immutable, complete capture.
  func moodPatches() throws -> [[Float]] {
    var count: Int32 = 0
    var rate = 0.0
    guard let pcm = mx_samples(handle, &count, &rate) else {
      throw MoodFrontend.Failure.unavailable
    }
    return try MoodFrontend.patches(UnsafeBufferPointer(start: pcm, count: Int(count)), rate: rate)
  }
}

enum MoodFrontend {
  enum Failure: Error { case unavailable, invalidPCM, silent }

  private static let targetRate = 16_000.0
  private static let patchLength = 95 * 160 + 400
  private static let patchHop = 7_680

  /// YAMNet input, three complete time-major [96, 64] patches. Never infer on padding.
  static func patches(_ pcm: UnsafeBufferPointer<Float>, rate: Double) throws -> [[Float]] {
    try Task.checkCancellation()
    guard (8_000...32_000).contains(rate), pcm.count.isMultiple(of: 2),
      pcm.count <= 2 * 8 * 32_000
    else { throw Failure.invalidPCM }
    let frames = pcm.count / 2
    let length = Int(Double(frames) * targetRate / rate)
    guard length >= patchLength + 2 * patchHop else { throw Failure.unavailable }
    let last = (length - patchLength) / patchHop

    var mono = [Double]()
    mono.reserveCapacity(frames)
    for i in 0..<frames {
      if i.isMultiple(of: 4096) { try Task.checkCancellation() }
      let left = Double(pcm[2 * i])
      let right = Double(pcm[2 * i + 1])
      guard left.isFinite, right.isFinite else { throw Failure.invalidPCM }
      mono.append(min(1, max(-1, (left + right) * 0.5)))
    }

    let filter = rate == targetRate ? nil : try Resampler(rate: rate)
    return try [0, last / 2, last].map { index in
      let start = index * patchHop
      let samples =
        try filter?.window(mono, start: start) ?? Array(mono[start..<(start + patchLength)])
      // A silent patch, including destructive stereo cancellation, is unreliable evidence.
      let mean = samples.reduce(0, +) / Double(patchLength)
      let energy = samples.reduce(0.0) { $0 + ($1 - mean) * ($1 - mean) }
      guard energy > Double(patchLength) * 1e-10 else { throw Failure.silent }
      return try logMel(samples)
    }
  }

  // TensorFlow's triangular weights interpolate in mel coordinates. The common
  // mel scaling factor cancels when converting to fractional band indices.
  private static let melWeights: [(bin: Int, band: Int, weight: Double)] = {
    let low = log1p(125.0 / 700)
    let step = (log1p(7500.0 / 700) - low) / 65
    var weights = [(Int, Int, Double)]()
    for bin in 1...256 {
      let hz = Double(bin) * targetRate / 512
      let position = (log1p(hz / 700) - low) / step - 1
      let lower = Int(floor(position))
      for band in lower...(lower + 1) where (0..<64).contains(band) {
        weights.append((bin, band, 1 - abs(position - Double(band))))
      }
    }
    return weights
  }()

  private static let hann = (0..<400).map { 0.5 - 0.5 * cos(2 * .pi * Double($0) / 400) }

  private static func logMel(_ samples: [Double]) throws -> [Float] {
    var result = [Float]()
    result.reserveCapacity(96 * 64)
    for frame in 0..<96 {
      try Task.checkCancellation()
      var x = Array(repeating: 0.0, count: 512)
      var power = Array(repeating: 0.0, count: 257)
      for i in hann.indices { x[i] = samples[frame * 160 + i] * hann[i] }
      AudioFeatureExtractor.spectrum(&x, &power)
      var mel = Array(repeating: 0.001, count: 64)
      for (bin, band, weight) in melWeights { mel[band] += sqrt(power[bin]) * weight }
      for value in mel { result.append(Float(log(value))) }
    }
    return result
  }

  /// Band-limited conversion only at selected output times. Interpolate between
  /// adjacent phases of a Blackman-windowed sinc to support fractional capture rates.
  private struct Resampler {
    private let radius = 96
    private let phases = 256
    private let stride: Double
    private let kernels: [[Double]]

    init(rate: Double) throws {
      stride = rate / targetRate
      let cutoff = 0.97 / max(1, stride)
      var table = [[Double]]()
      for phase in 0...phases {
        if phase.isMultiple(of: 32) { try Task.checkCancellation() }
        var taps = [Double]()
        for i in (1 - radius)...radius {
          let x = Double.pi * (Double(i) - Double(phase) / Double(phases))
          let w = x / Double(radius)
          let window = 0.42 + 0.5 * cos(w) + 0.08 * cos(2 * w)
          taps.append(window * (x == 0 ? cutoff : sin(x * cutoff) / x))
        }
        let sum = taps.reduce(0, +)
        table.append(taps.map { $0 / sum })
      }
      kernels = table
    }

    func window(_ input: [Double], start: Int) throws -> [Double] {
      var output = [Double]()
      output.reserveCapacity(patchLength)
      for n in start..<(start + patchLength) {
        if n.isMultiple(of: 256) { try Task.checkCancellation() }
        let position = Double(n) * stride
        let base = Int(position)
        let phase = (position - Double(base)) * Double(phases)
        let index = Int(phase)
        let fraction = phase - Double(index)
        let a = kernels[index]
        let b = kernels[index + 1]
        let origin = base + 1 - radius
        var value = 0.0
        for tap in max(0, -origin)..<min(a.count, input.count - origin) {
          value += input[origin + tap] * (a[tap] + fraction * (b[tap] - a[tap]))
        }
        output.append(min(1, max(-1, value)))
      }
      return output
    }
  }
}
