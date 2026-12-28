import Foundation
import MeloDSP

extension DSPProcessingGraph {
  func capture(_ buffer: UnsafeMutableRawPointer?, frames: Int) {
    mx_capture(handle, buffer?.assumingMemoryBound(to: Float.self), Int32(frames))
  }

  public func analyze() -> AudioFeatures? {
    var count: Int32 = 0
    var rate = 0.0
    guard let pcm = mx_samples(handle, &count, &rate) else { return nil }
    return AudioFeatureExtractor.measure(
      UnsafeBufferPointer(start: pcm, count: Int(count)), rate: rate)
  }
}

public struct AudioFeatures: Codable, Sendable, Equatable {
  public let bpm: Double?
  public let beats: [Double]
  public let density, low, mid, high, rms, peak, rangeDB, loudnessDB: Double
  public let centroid, rolloff, transient, correlation: Double
}

enum AudioFeatureExtractor {
  // Radix-2 FFT, accumulated power of both channels (including anti-phase signals).
  static func spectrum(_ input: inout [Double], _ power: inout [Double]) {
    let n = input.count
    var imag = Array(repeating: 0.0, count: n)
    var j = 0
    for i in 1..<n {
      var bit = n >> 1
      while j & bit != 0 {
        j ^= bit
        bit >>= 1
      }
      j ^= bit
      if i < j { input.swapAt(i, j) }
    }
    var half = 1
    while half < n {
      let angle = -Double.pi / Double(half)
      let c = cos(angle)
      let s = sin(angle)
      for start in stride(from: 0, to: n, by: half * 2) {
        var u = 1.0
        var v = 0.0
        for a in start..<(start + half) {
          let b = a + half
          let r = input[b] * u - imag[b] * v
          let t = input[b] * v + imag[b] * u
          input[b] = input[a] - r
          imag[b] = imag[a] - t
          input[a] += r
          imag[a] += t
          (u, v) = (u * c - v * s, u * s + v * c)
        }
      }
      half *= 2
    }
    for i in power.indices { power[i] += input[i] * input[i] + imag[i] * imag[i] }
  }

  static func measure(_ pcm: UnsafeBufferPointer<Float>, rate: Double) -> AudioFeatures? {
    let n = 1024
    let hop = 256
    let frames = pcm.count / 2
    guard frames >= n else { return nil }
    var ll = 0.0
    var rr = 0.0
    var lr = 0.0
    var peak = 0.0
    for i in 0..<frames {
      let l = Double(pcm[2 * i])
      let r = Double(pcm[2 * i + 1])
      ll += l * l
      rr += r * r
      lr += l * r
      peak = max(peak, abs(l), abs(r))
    }
    guard peak > 0.0001 else { return nil }
    let rms = sqrt((ll + rr) / (2 * Double(frames)))
    var power = Array(repeating: 0.0, count: n / 2)
    let window = (0..<n).map { 0.5 - 0.5 * cos(2 * .pi * Double($0) / Double(n)) }
    var levels = [Double]()
    var onsets = [Double]()
    var previous = 0.0
    for start in stride(from: 0, through: frames - n, by: hop) {
      if Task.isCancelled { return nil }
      var energy = 0.0
      for c in 0...1 {
        var x = window
        for k in 0..<n {
          let value = Double(pcm[2 * (start + k) + c])
          x[k] *= value
          if k < hop { energy += value * value }
        }
        spectrum(&x, &power)
      }
      let level = sqrt(energy / Double(2 * hop))
      levels.append(level)
      onsets.append(max(0, level - previous))
      previous = level
    }
    let dt = Double(hop) / rate
    let attacks = onsets.indices.filter {
      onsets[$0] > rms * 0.22 && ($0 == 0 || onsets[$0] > onsets[$0 - 1])
    }
    var best = 0.0
    var period = 0
    let norm = onsets.reduce(0) { $0 + $1 * $1 }
    for lag in Int(60 / (190 * dt))...Int(60 / (65 * dt)) where lag < onsets.count {
      var sum = 0.0
      for i in lag..<onsets.count { sum += onsets[i] * onsets[i - lag] }
      if sum > best {
        best = sum
        period = lag
      }
    }
    let bpm =
      best > 0.18 * norm && period > 0 && attacks.count >= 3 ? 60 / (dt * Double(period)) : nil
    var beats = [Double]()
    if bpm != nil, let first = attacks.first {
      beats = stride(from: first, to: onsets.count, by: period).map { Double($0) * dt }
    }
    let total = max(1e-18, power.reduce(0, +))
    var low = 0.0
    var high = 0.0
    var centroid = 0.0
    var roll = 0.0
    var cumulative = 0.0
    for i in power.indices {
      let hz = Double(i) * rate / Double(n)
      let part = power[i] / total
      if hz < 250 { low += part }
      if hz >= 4000 { high += part }
      centroid += part * hz
      if cumulative < 0.85 { roll = hz }
      cumulative += part
    }
    levels.sort()
    let range =
      20 * log10(max(1e-6, levels[levels.count * 9 / 10]) / max(1e-6, levels[levels.count / 10]))
    let loudness = 20 * log10(max(1e-8, rms)) + 10 * log10(max(0.1, 1 - 0.6 * low + 0.25 * high))
    return AudioFeatures(
      bpm: bpm, beats: beats, density: Double(attacks.count) * rate / Double(frames),
      low: low, mid: max(0, 1 - low - high), high: high, rms: rms, peak: peak, rangeDB: range,
      loudnessDB: loudness, centroid: centroid, rolloff: roll,
      transient: (onsets.max() ?? 0) / max(1e-8, rms), correlation: lr / max(1e-12, sqrt(ll * rr)))
  }
}

extension DSPProcessingGraph {
  public var supported: Bool { handle != nil }
  public var ready: Bool {
    var count: Int32 = 0
    var rate = 0.0
    return mx_samples(handle, &count, &rate) != nil
  }
}
