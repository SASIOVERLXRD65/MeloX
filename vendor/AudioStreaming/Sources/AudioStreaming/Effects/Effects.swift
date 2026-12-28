import Foundation
import MeloDSP

public enum SoundEffectPreset: String, CaseIterable, Sendable {
  case intelligent = "智能音效"
  case original = "原声"
  case vocal = "悦耳人声"
  case wide = "全景环绕"
  case vinyl = "原声黑胶"
  case bass = "低音增强"
  case live = "现场音乐"
  case night = "深夜模式"
  case fidelity = "高保真"
  case custom = "自定义"

  public func parameters(eq: [Double], trim: Double) -> SoundParameters {
    switch self {
    case .intelligent, .original: return .init(bypass: true)
    case .vocal:
      return .init(
        eq: [-1, -1, 0, -1, 0, 1, 2.5, 1.5, 0, 0], trim: -0.6, compression: 0.23, deess: 0.65)
    case .wide: return .init(trim: -0.8, width: 0.44)
    case .vinyl: return .init(eq: [-2, 0, 1, 0.8, 0, 0, 0, -0.5, -1, -2], trim: -0.9, drive: 0.8)
    case .bass: return .init(eq: [2, 2, 1, 0, 0, 0, 0, 0, 0, 0], trim: -1.2, bass: 0.6)
    case .live: return .init(trim: -0.4, width: 0.14, room: 0.2)
    case .night: return .init(trim: 1.5, compression: 0.8, match: false)
    case .fidelity: return .init(match: false)
    case .custom: return .init(eq: eq, trim: trim, match: false)
    }
  }
}

public struct SoundParameters: Equatable, Sendable {
  var eq = Array(repeating: 0.0, count: 10)
  var trim = 0.0, compression = 0.0, bass = 0.0, width = 0.0
  var room = 0.0, drive = 0.0, deess = 0.0
  var match = true
  var bypass = false
}

public final class DSPProcessingGraph: @unchecked Sendable {
  let handle: OpaquePointer?
  init(rate: Double, channels: Int) { handle = mx_new(rate, Int32(channels)) }
  deinit { mx_free(handle) }

  @MainActor public func apply(_ p: SoundParameters, strength: Double) {
    let mix = p.bypass ? 0 : min(1, max(0, strength))
    let amount = sin(mix * .pi / 2)
    let bands =
      p.eq.count == 10 ? p.eq.map { Float($0 * amount) } : Array(repeating: Float.zero, count: 10)
    mx_set(
      handle, bands, Float(p.trim * amount), Float(p.compression * mix),
      Float(p.bass * amount), Float(p.width * amount), Float(p.room * mix),
      Float(p.drive * mix), Float(p.deess * amount), p.match ? 1 : 0, Float(min(1, mix * 5)))
  }

  func render(_ data: UnsafeMutableRawPointer?, frames: Int) {
    mx_render(handle, data?.assumingMemoryBound(to: Float.self), Int32(frames))
  }
}
