import Foundation

/// One immutable backing track per deck load. The original PCM supplies the residual vocal stem.
public final class AccompanimentMix: @unchecked Sendable {
    private let lock = NSLock()
    private var backing: [Float] = []
    private var target: Float = 1
    private var gain: Float = 1
    private let step: Float

    public init(sampleRate: Double) {
        step = 1 / Float(max(1, sampleRate * 0.025))
    }

    public func install(_ samples: [Float]) {
        lock.lock()
        backing = samples
        lock.unlock()
    }

    public func setVocals(_ value: Float) {
        lock.lock()
        target = value.isFinite ? min(1, max(0, value)) : 1
        lock.unlock()
    }

    // Called before effects. Never wait for the UI or advance through underrun padding.
    func render(_ pcm: UnsafeMutablePointer<Float>, offset: Int, frames: Int, channels: Int) {
        guard lock.try() else { return }
        defer { lock.unlock() }
        guard channels > 0, offset >= 0, frames > 0, offset <= backing.count / channels - frames,
              target != 1 || gain != 1 else { return }
        for frame in 0..<frames {
            gain += min(step, max(-step, target - gain))
            if gain == 1 && target == 1 { break }
            for channel in 0..<channels {
                let i = frame * channels + channel
                let stem = backing[offset * channels + i]
                pcm[i] = stem + gain * (pcm[i] - stem)
            }
        }
    }
}
