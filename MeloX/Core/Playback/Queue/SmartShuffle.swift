import Foundation

struct ShufflePreferences: Equatable, Codable {
    enum Strategy: String, CaseIterable, Codable {
        case pure, balanced, custom
    }

    var strategy: Strategy = .balanced
    // Normalized screen coordinates. Positive Y points toward similar styles.
    var frequency = 0.5
    var similarity = 0.5
}

/// Use actual playback starts, including non-shuffled and offline sessions.
/// Never request audio analysis just to rearrange a queue.
struct ShuffleHistory {
    private(set) var starts: [Int] = []
    private(set) var tempos: [Int: Double] = [:]

    init(starts: [Int] = []) {
        self.starts = Array(starts.suffix(512))
    }

    mutating func record(_ id: Int) {
        guard id != 0 else { return }
        starts.append(id)
        if starts.count > 512 {
            let expired = starts.removeFirst()
            if !starts.contains(expired) { tempos[expired] = nil }
        }
    }

    mutating func recordTempo(_ bpm: Double, for id: Int) {
        guard bpm.isFinite, bpm > 0, starts.contains(id) else { return }
        tempos[id] = bpm
    }
}

enum SmartShuffle {
    private struct Track {
        let id: Int
        let artist: Int?
        let album: Int?
        let tempo: Double?
        let frequency: Double

        // Song has no genre field. Use the available musical metadata only.
        func affinity(to other: Track) -> Double {
            var score = 0.0
            if let artist, artist == other.artist { score += 0.65 }
            if let album, album == other.album { score += 0.35 }
            if let tempo, let previous = other.tempo {
                score += 0.5 * (1 - min(1, abs(tempo - previous) / 45))
            }
            return score
        }
    }

    /// Positions, not song IDs, identify entries (including duplicates).
    /// The prefix can include an incoming deck already audible in AutoMix.
    static func order<R: RandomNumberGenerator>(
        songs: [Song], prefix: [Int], remaining: [Int],
        preferences: ShufflePreferences, history: ShuffleHistory, using rng: inout R
    ) -> [Int] {
        var pool = remaining.shuffled(using: &rng)
        guard preferences.strategy != .pure, pool.count > 1 else { return prefix + pool }

        var counts: [Int: Int] = [:]
        for id in history.starts { counts[id, default: 0] += 1 }
        let recent = Set(history.starts.suffix(12))
        let tracks = songs.map { song -> Track in
            let count = Double(counts[song.id, default: 0])
            let artist = song.artists.first?.id
            let album = song.album?.id
            return Track(
                id: song.id, artist: artist == 0 ? nil : artist,
                album: album == 0 ? nil : album, tempo: history.tempos[song.id],
                frequency: count / (count + 2)
            )
        }
        let balanced = preferences.strategy == .balanced
        let frequencyBias = balanced ? -0.4 : 2 * preferences.frequency - 1
        let styleBias = balanced ? -0.85 : 2 * preferences.similarity - 1
        var result = prefix
        result.reserveCapacity(songs.count)
        // A bounded random sample keeps long playlists linear. Swap the
        // winner out in O(1), letting weaker candidates compete again later.
        while !pool.isEmpty {
            let previous = result.last.map { tracks[$0] }
            let earlier = result.count >= 2 ? tracks[result[result.count - 2]] : nil
            var winner = pool.count - 1
            var best = -Double.infinity
            for slot in pool.indices.suffix(12) {
                let track = tracks[pool[slot]]
                var score = Double.random(in: 0..<1, using: &rng)
                score += frequencyBias * track.frequency * 1.8
                if let previous {
                    score += styleBias * track.affinity(to: previous)
                    if track.id != 0 && track.id == previous.id { score -= 5 }
                }
                if balanced {
                    if result.count - prefix.count < 5 && recent.contains(track.id) { score -= 1 }
                    if let artist = track.artist, artist == earlier?.artist { score -= 0.45 }
                }
                if score > best {
                    best = score
                    winner = slot
                }
            }
            pool.swapAt(winner, pool.count - 1)
            result.append(pool.removeLast())
        }
        return result
    }
}
