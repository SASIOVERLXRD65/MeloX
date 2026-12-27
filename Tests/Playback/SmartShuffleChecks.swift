import Foundation

// Compile alongside the production shuffle, queue and persistence sources.
enum L10n {
    static func string(_ key: String) -> String { key }
}

struct Song: Codable {
    struct Credit: Codable { let id: Int }
    let id: Int
    var artists: [Credit] = []
    var album: Credit?
}

private struct SeededRandom: RandomNumberGenerator {
    var state: UInt64 = 17
    mutating func next() -> UInt64 {
        state ^= state << 13
        state ^= state >> 7
        state ^= state << 17
        return state
    }
}

@main
struct SmartShuffleChecks {
    @MainActor static func main() {
        var rng = SeededRandom()
        var history = ShuffleHistory()
        for _ in 0..<600 { history.record(2) }
        precondition(history.starts.count == 512)
        history.recordTempo(120, for: 2)
        history.recordTempo(.nan, for: 2)
        precondition(history.tempos[2] == 120)

        let songs = (1...12).map { Song(id: $0, artists: [.init(id: $0 % 2 + 1)]) }
        let pool = Array(1..<songs.count)
        let pure = ShufflePreferences(strategy: .pure)
        var reference = rng
        let order = SmartShuffle.order(
            songs: songs, prefix: [0], remaining: pool,
            preferences: pure, history: history, using: &rng
        )
        precondition(order == [0] + pool.shuffled(using: &reference))

        func first(_ preferences: ShufflePreferences, candidates: [Int]) -> Int {
            SmartShuffle.order(
                songs: songs, prefix: [0], remaining: candidates,
                preferences: preferences, history: history, using: &rng
            )[1]
        }
        var similar = 0
        var different = 0
        var balanced = 0
        for _ in 0..<300 {
            precondition(first(.init(strategy: .custom, frequency: 1), candidates: [1, 2]) == 1)
            precondition(first(.init(strategy: .custom, frequency: 0), candidates: [1, 2]) == 2)
            if first(.init(strategy: .custom, similarity: 1), candidates: [2, 3]) == 2 { similar += 1 }
            if first(.init(strategy: .custom, similarity: 0), candidates: [2, 3]) == 3 { different += 1 }
            if first(.init(), candidates: [2, 3]) == 3 { balanced += 1 }
            precondition(first(.init(), candidates: [1, 3]) == 3)
        }
        precondition(min(similar, different, balanced) > 225)
        print("PASS: pure permutations, frequency extremes, style and artist spacing")

        for strategy in ShufflePreferences.Strategy.allCases {
            for size in 0...40 {
                var queue = PlaybackQueue()
                let duplicates = (0..<size).map { Song(id: $0 % 4) }
                let initial = Array(duplicates.indices.reversed())
                queue.replace(with: duplicates, startingAt: size / 2, shuffleOrder: initial)
                let before = queue.currentIndex
                let upcoming = queue.upcomingIndices(wraps: false)
                for pin in [true, false] {
                    let result = queue.reshuffledOrder(
                        preferences: .init(strategy: strategy), history: history, keepNext: pin
                    )
                    let fixed = min(size, size - upcoming.count + (pin ? 1 : 0))
                    precondition(result.prefix(fixed) == initial.prefix(fixed))
                    precondition(result.sorted() == Array(duplicates.indices))
                    queue.setShuffleOrder(result)
                    precondition(queue.currentIndex == before && queue.isShuffled)
                    precondition(queue.upcomingIndices(wraps: false).sorted() == upcoming.sorted())
                }
                if size > 0 {
                    queue.insertNext(Song(id: 999))
                    queue.append(Song(id: 1000))
                    precondition(queue.move(by: 1, wraps: false) && queue.currentSong?.id == 999)
                    precondition(queue.move(by: -1, wraps: false) && queue.currentIndex == before)
                    precondition(queue.upcomingIndices(wraps: true).count == size + 1)
                }
                queue.setShuffleOrder(nil)
                precondition(!queue.isShuffled && queue.currentIndex == before)
                let normal = queue.reshuffledOrder(preferences: pure, history: history, keepNext: false)
                precondition(Array(normal.prefix(before + 1)) == Array(queue.songs.indices.prefix(before + 1)))
            }
        }
        print("PASS: empty/single/duplicate queues, prefix, AutoMix, repeat, next and previous")

        var edited = PlaybackQueue()
        edited.replace(with: songs, startingAt: 1, shuffleOrder: [0, 1, 3, 2] + Array(4..<12))
        edited.moveUpcomingSongs(fromOffsets: IndexSet(integer: 1), toOffset: 0, wraps: false)
        precondition(edited.upcomingIndices(wraps: false).first == 2)
        var restoredQueue = PlaybackQueue()
        restoredQueue.restore(
            songs: songs, currentIndex: edited.currentIndex, isShuffled: true,
            shuffledOrder: edited.persistedShuffleOrder
        )
        precondition(restoredQueue.upcomingIndices(wraps: false) == edited.upcomingIndices(wraps: false))
        precondition(restoredQueue.select(index: 11) && !restoredQueue.canMove(by: 1, wraps: false))
        precondition(restoredQueue.move(by: 1, wraps: true) && restoredQueue.currentIndex == 0)
        restoredQueue.setShuffleOrder([0, 0])
        precondition(!restoredQueue.isShuffled)
        print("PASS: manual edits, resume, wrap and malformed shuffle recovery")

        let suite = "MeloX.shuffle.tests." + UUID().uuidString
        let defaults = UserDefaults(suiteName: suite)!
        defer { defaults.removePersistentDomain(forName: suite) }
        let storage = PlaybackPersistence(defaults: defaults)
        precondition(storage.loadShufflePreferences() == nil)
        let custom = ShufflePreferences(strategy: .custom, frequency: 0.12, similarity: 0.87)
        storage.saveShufflePreferences(custom)
        storage.saveShuffleHistory(history)
        storage.clear()
        let restored = PlaybackPersistence(defaults: defaults)
        precondition(restored.loadShufflePreferences() == custom)
        precondition(restored.loadShuffleHistory().starts == history.starts)
        storage.saveShufflePreferences(.init(strategy: .custom, frequency: -2, similarity: 3))
        precondition(restored.loadShufflePreferences() == .init(strategy: .custom, frequency: 0, similarity: 1))
        defaults.set(Data([0]), forKey: "player.shufflePreferences.v1")
        precondition(restored.loadShufflePreferences() == nil)
        print("PASS: independent preferences, history and corrupt storage")
    }
}
