import Foundation

struct PlaybackSnapshot: Codable {
    let queue: [Song]
    let currentIndex: Int
    let progress: TimeInterval
    let repeatMode: String
    let isShuffled: Bool
    let shuffledOrder: [Int]
    let volume: Double
    let historySourceID: Int?
    let heartModeEnabled: Bool?
    let privateRoamingEnabled: Bool?
    let autoplayEnabled: Bool?
    let autoMixEnabled: Bool?
    let queueModeIndicator: String?
}

@MainActor
final class PlaybackPersistence {
    private enum Key {
        static let snapshot = "player.playbackSnapshot"
        static let shufflePreferences = "player.shufflePreferences.v1"
        static let shuffleStarts = "player.shuffleStarts.v1"
    }

    private let defaults: UserDefaults

    init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
    }

    // Independent of the snapshot: clearing a queue or turning shuffle off
    // must not erase the user's strategy or the last custom coordinates.
    func loadShufflePreferences() -> ShufflePreferences? {
        guard let data = defaults.data(forKey: Key.shufflePreferences),
              var value = try? JSONDecoder().decode(ShufflePreferences.self, from: data)
        else { return nil }
        value.frequency = min(1, max(0, value.frequency))
        value.similarity = min(1, max(0, value.similarity))
        return value
    }

    func saveShufflePreferences(_ preferences: ShufflePreferences) {
        guard let data = try? JSONEncoder().encode(preferences) else { return }
        defaults.set(data, forKey: Key.shufflePreferences)
    }

    func loadShuffleHistory() -> ShuffleHistory {
        let starts = defaults.array(forKey: Key.shuffleStarts) as? [Int]
            ?? defaults.array(forKey: "playback.recentShuffleStarts") as? [Int]
        return ShuffleHistory(starts: starts ?? [])
    }

    func saveShuffleHistory(_ history: ShuffleHistory) {
        defaults.set(history.starts, forKey: Key.shuffleStarts)
    }

    func load() -> PlaybackSnapshot? {
        guard let data = defaults.data(forKey: Key.snapshot) else { return nil }
        return try? JSONDecoder().decode(PlaybackSnapshot.self, from: data)
    }

    func save(_ snapshot: PlaybackSnapshot) {
        guard let data = try? JSONEncoder().encode(snapshot) else { return }
        defaults.set(data, forKey: Key.snapshot)
    }

    func clear() {
        defaults.removeObject(forKey: Key.snapshot)
    }
}
