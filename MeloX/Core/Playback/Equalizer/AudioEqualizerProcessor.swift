import AVFoundation
import AudioStreaming

@MainActor
final class AudioEqualizerProcessor {
    let adaptive = AdaptiveDeck()
    private var configuration: AudioEqualizerConfiguration
    private weak var effects: DSPProcessingGraph?
    private var autoMixEqualizer: AVAudioUnitEQ?

    init(configuration: AudioEqualizerConfiguration) {
        self.configuration = configuration
    }

    func attach(to player: AudioStreaming.AudioPlayer) {
        effects = player.effects
        AudioEffectStateManager.shared.register(self)
        let autoMixEqualizer = AVAudioUnitEQ(numberOfBands: 3)
        self.autoMixEqualizer = autoMixEqualizer
        for (band, frequency) in zip(autoMixEqualizer.bands, [120.0, 1_500, 7_000]) {
            band.filterType = .parametric
            band.frequency = Float(frequency)
            band.bandwidth = 1.4
            band.bypass = false
        }
        update(configuration: configuration)
        player.attach(nodes: [autoMixEqualizer])
    }

    func update(configuration: AudioEqualizerConfiguration) {
        self.configuration = configuration
        refresh()
    }

    func refresh() {
        let state = AudioEffectStateManager.shared
        let mode = state.mode == .custom && !configuration.isEnabled ? .original : state.mode
        let smart = adaptive.parameters(active: mode == .intelligent, warmth: state.warmth)
        let params = smart ?? mode.parameters(eq: configuration.bandGains, trim: configuration.preamp)
        effects?.apply(params, strength: state.compare ? 0 : state.strength)
    }

    func setAutoMixGains(low: Float, mid: Float, high: Float) {
        guard let autoMixEqualizer else { return }
        for (band, gain) in zip(autoMixEqualizer.bands, [low, mid, high]) { band.gain = gain }
    }
}
