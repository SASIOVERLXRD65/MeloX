import Foundation

/// A snapshot of a routed port, never a claim about paired or nearby devices.
struct PlaybackOutput: Identifiable, Equatable {
    enum Transport { case bluetooth, wiredHeadphones, airPlay, speaker, other }

    let id: String
    let name: String
    let transport: Transport

    // A user can rename any accessory. Only use the name for iconography.
    var symbol: String {
        switch transport {
        case .bluetooth:
            let label = name.lowercased()
            if label.contains("airpods max") { return "airpodsmax" }
            if label.contains("airpods pro") { return "airpodspro" }
            if label.contains("airpods") { return "airpods" }
            return "hifispeaker"
        case .wiredHeadphones: return "headphones"
        case .airPlay: return "airplayaudio"
        case .speaker: return "speaker.wave.2.fill"
        case .other: return "waveform"
        }
    }
}
