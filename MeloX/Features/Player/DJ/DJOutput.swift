@preconcurrency import AVFoundation
import AudioStreaming

@MainActor final class DJOutput {
  let mixer: DJMixer
  private let engine = AVAudioEngine()

  init() throws {
    guard let mixer = DJMixer(),
      let format = AVAudioFormat(standardFormatWithSampleRate: 44100, channels: 2)
    else { throw DJError.audio }
    self.mixer = mixer
    let source = AVAudioSourceNode(format: format) { @Sendable _, _, frames, list in
      let buffers = UnsafeMutableAudioBufferListPointer(list)
      guard buffers.count == 2,
        let left = buffers[0].mData?.assumingMemoryBound(to: Float.self),
        let right = buffers[1].mData?.assumingMemoryBound(to: Float.self)
      else { return -50 }
      mixer.render(left, right, frames: Int32(frames))
      return noErr
    }
    engine.attach(source)
    engine.connect(source, to: engine.mainMixerNode, format: format)
  }

  func start(volume: Double) throws {
    try AudioPlaybackSessionConfigurator.activate()
    engine.mainMixerNode.outputVolume = Float(min(1, max(0, volume)))
    engine.prepare()
    try engine.start()
  }

  var running: Bool { engine.isRunning }
  func suspend() { engine.pause() }
  func stop() { engine.stop() }
}
