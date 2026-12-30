import Foundation

struct Song: Decodable {
    let id: Int
    var isPodcastProgram: Bool { id == 7 }
    var musicSource: String? { id == 8 ? "plugin" : nil }
    var album: Song? { Song(id: 91) }
    var durationMS: Int { 60_000 }
    var cloudShuffleID: Int { id }
}

// RECENT_MODELS
enum APIError: Error {
    case invalidResponse
    case server(statusCode: Int, message: String)
    case emptyResponse(statusCode: Int)
}

@MainActor final class Client {
    var playbackAccountKey: String? = "scope-A"
    var receipts: [Result<String, Error>] = []
    var writes: [(String, [String: Any])] = []
    var duringWrite: (() -> Void)?
    var recent = #"{"code":200,"data":{"list":[]}}"#
    var reads = 0
    func eapi<T: Decodable>(_ path: String, data: [String: Any], authenticated: Bool,
                            domain: String? = nil, cookieOS: String? = nil) async throws -> T {
        precondition(authenticated && playbackAccountKey != nil)
        if path == "/api/play-record/song/list" {
            return try await weapi(path, data: data)
        }
        precondition(path == "/api/feedback/weblog" && domain == "https://clientlog.music.163.com")
        precondition(cookieOS == "osx")
        let raw = Data((data["logs"] as! String).utf8)
        let logs = try JSONSerialization.jsonObject(with: raw) as! [[String: Any]]
        precondition(logs.count == 1)
        let fields = logs[0]["json"] as! [String: Any]
        precondition(fields["mainsiteWeb"] as? String == "1" && fields["mainsite"] as? String == "1")
        precondition(fields["type"] as? String == "song")
        writes.append((logs[0]["action"] as! String, fields))
        duringWrite?()
        let json = receipts.isEmpty ? #"{"code":200}"# : try receipts.removeFirst().get()
        return try JSONDecoder().decode(T.self, from: Data(json.utf8))
    }
    func weapi<T: Decodable>(_ path: String, data: [String: Any]) async throws -> T {
        precondition(path == "/api/play-record/song/list" && data["limit"] as? Int == 100)
        reads += 1
        return try JSONDecoder().decode(T.self, from: Data(recent.utf8))
    }
}

@MainActor final class NeteaseAPI {
    let client = Client()
    func validate(responseCode: Int, message: String?) throws {
        if responseCode != 200 { throw APIError.server(statusCode: responseCode, message: "") }
    }
    // RECENT_REQUEST
}

final class Engine {
    enum State { case playing, paused, loading, idle }
    let airPlayOutputLatency = 0, expectsPlaybackToContinue = false
    var onOutputRouteChanged: (() -> Void)?
    var onStateChanged: ((State) -> Void)?
    var onPlaybackClockChanged: ((AudioPlaybackClockSample) -> Void)?
    var onDurationChanged: ((Double) -> Void)?
    var onPlaybackEnded: (() -> Void)?
    var onFailure: ((Error) -> Void)?
    var onInterruptionBegan: ((Bool) -> Void)?
    var onInterruptionEnded: ((Bool) -> Void)?
    var onOutputDeviceDisconnected: (() -> Void)?
    func play() { onStateChanged?(.playing) }
    func advance() {
        play()
        tick(0, 0)
        tick(0.5, 0.5)
    }
    func tick(_ position: Double, _ time: Double, rate: Double = 1,
              origin: AudioPlaybackClockSample.Origin = .periodic) {
        onPlaybackClockChanged?(.init(position: position, rate: rate,
            sampledAt: Date(timeIntervalSince1970: time), origin: origin))
    }
}

final class Store {
    struct Services {
        var airPlayLyricsLatency = 0
        func record(_ id: Int) {}
        func recordPlayback(_ song: Song) {}
        func saveShuffleHistory(_ history: Services) {}
        func cancel() {}
        func remember(_ id: Int) {}
        func synchronizePeriodic(to: Double, rate: Double, at: Date, duration: Double) {}
    }
    struct Queue {
        var songs: [Song] = []
        var index = 0
        mutating func select(index: Int) -> Bool { self.index = index; return true }
        mutating func replace(with songs: [Song], startingAt: Int, shuffleOrder: [Int]?) {
            self.songs = songs
            index = startingAt
        }
        func setShuffleOrder(_ order: [Int]?) {}
    }
    enum Mode { case one, all }
    let historyRecorder: PlaybackHistoryRecorder
    let engine = Engine()
    var settings = Services(), shuffle = Services(), shuffleHistory = Services()
    let persistence = Services(), downloads = Services(), playbackTimelineClock = Services()
    var playbackQueue = Queue()
    var queue: [Song] { playbackQueue.songs }
    var listenTogetherDisplaySongIDs: [Int] { queue.map(\.id) }
    var currentSong: Song?
    var historySourceID: Int?, shufflePreferences: Int?, playbackIssue: Int?
    var repeatMode = Mode.all
    var hasRecordedCurrentStart = false, isShuffled = false, isHeartModeActive = false
    var isPlaying = false, isLoading = false, currentLoadShouldAutoplay = false
    var isResolvingSource = false, shouldResumeAfterInterruption = false
    var loadGeneration = 0, playbackRecoveryAttempts = 0, lastPersistedSecond = 0
    var duration = 60.0, progress = 0.0, playbackDurationLimit = 60.0
    var endings = 0
    init(_ recorder: PlaybackHistoryRecorder) { historyRecorder = recorder; bindEngine() }
    func loadCurrentSong(autoplay: Bool, startAt: Double = 0, reportsToRoom: Bool,
                         queueChanged: Bool = false) async {
        loadGeneration += 1
        currentSong = queue[playbackQueue.index]
        engine.onStateChanged?(.loading)
    }
    func moveToNext(recordingCurrentPlayback: Bool) async {
        precondition(!recordingCurrentPlayback)
        endings += 1
    }
    func seek(to: Double) {}
    func clampedPlaybackPosition(_ value: Double) -> Double { value }
    func reanchorPlaybackTimeline(to: Double, rate: Double, at: Date) {}
    func handleEngineFailure(_ error: Error) async {}
    func handleAudioInterruptionBegan(_ event: Bool) {}
    func handleAudioInterruptionEnded(shouldResume: Bool) {}
    func newShuffleOrder(for songs: [Song], keeping: Int) async throws -> [Int] { [] }
    func updateQueueModeIndicator() {}
    func endPrivateRoaming() {}
    func updateNowPlayingState() {}
    func scheduleBeatAnalysisIfNeeded() {}
    func prepareAutoMixIfNeeded() {}
    func updateNowPlayingLyricMetadata() {}
    func updateLyricsLiveActivity() {}
    func updateLyricsNotification() {}
    func persistSnapshot() {}
    // PLAYER_ACTIONS
}

@main struct HistoryChecks {
    static func settle(_ recorder: PlaybackHistoryRecorder) async {
        for _ in 0..<1000 {
            await Task.yield()
            if recorder.pendingCount == 0 || recorder.waiting { return }
        }
        fatalError("Outbox did not settle")
    }

    static func main() async {
        let suite = "history-tests-" + UUID().uuidString
        let defaults = UserDefaults(suiteName: suite)!
        defer { defaults.removePersistentDomain(forName: suite) }
        let api = NeteaseAPI(), client = api.client
        func recorder() -> PlaybackHistoryRecorder { PlaybackHistoryRecorder(api: api, defaults: defaults) }
        let r = recorder(), store = Store(r), engine = store.engine
        let a = Song(id: 10), b = Song(id: 20)
        await store.play(a, in: [a, b], sourceID: 47, startAt: 10)
        precondition(r.pendingCount == 0)
        engine.play()
        engine.tick(10, 0)
        precondition(r.pendingCount == 0 && client.writes.isEmpty)
        engine.onStateChanged?(.paused)
        engine.tick(14, 4, rate: 0, origin: .stateChanged)
        engine.play()
        engine.tick(14, 90, origin: .stateChanged)
        engine.tick(48, 91, origin: .seekCompleted)
        engine.tick(51, 94)
        await store.playFromQueue(at: 1)
        engine.play()
        engine.tick(0, 100)
        engine.tick(8, 108)
        engine.tick(59, 109, origin: .seekCompleted)
        engine.tick(60, 110, rate: 0, origin: .stateChanged)
        engine.onPlaybackEnded?()
        while store.endings == 0 { await Task.yield() }
        await settle(r)
        precondition(client.writes.map { $0.0 } == ["startplay", "play", "startplay", "play"])
        precondition(client.writes.allSatisfy { $0.1["content"] as? String == "id=47" })
        precondition(client.writes[1].1["time"] as? Int == 7 && client.writes[3].1["time"] as? Int == 9)
        precondition(client.writes[1].1["sourceId"] as? Int == 47)
        print("PASS: play, loading, pause/resume, seek, queue switch, natural EOF and source")
        await r.checkRecent()
        precondition(r.readback == .missing)
        client.recent = #"{"code":200}"#
        await r.checkRecent()
        precondition(r.readback == .failed)
        client.recent = #"{"code":200,"data":{"list":[{"data":{"id":20}}]}}"#
        await r.checkRecent()
        precondition(r.readback == .present && client.writes.count == 4 && client.reads == 3)
        print("PASS: recent list missing, read failure, server membership without re-submission")

        engine.play()
        engine.tick(0, 120)
        engine.tick(4, 124)
        await settle(r)
        client.receipts = [.failure(URLError(.notConnectedToInternet))]
        await store.play(a, sourceID: -1)
        await settle(r)
        precondition(r.waiting && r.pendingCount == 1 && client.writes.count == 6)
        let restarted = recorder()
        restarted.resumePending()
        restarted.resumePending()
        await settle(restarted)
        precondition(client.writes.count == 7 && client.writes.last?.0 == "play")
        precondition(client.writes.last?.1["time"] as? Int == 4)
        print("PASS: replay after queue end, offline restart, no duplicate accepted start")

        let second = Store(restarted)
        await second.play(a, sourceID: -5)
        second.engine.advance()
        await settle(restarted)
        precondition(client.writes.last?.1["content"] as? String == "id=91")
        second.engine.tick(3, 3)
        client.playbackAccountKey = "scope-B"
        await second.play(b)
        await settle(restarted)
        precondition(client.writes.count == 8 && restarted.latestID == nil)
        client.playbackAccountKey = nil
        second.engine.advance()
        client.playbackAccountKey = "scope-B"
        for id in [-1, 0, 7, 8] {
            await second.play(Song(id: id))
            second.engine.advance()
        }
        await settle(restarted)
        precondition(client.writes.count == 8)
        print("PASS: album fallback, account change, logged out, local/podcast/plugin exclusions")

        client.duringWrite = {
            client.playbackAccountKey = "scope-C"
            restarted.resumePending()
        }
        await second.play(a)
        second.engine.advance()
        await settle(restarted)
        client.duringWrite = nil
        precondition(restarted.latestID == nil && restarted.issue == nil)
        print("PASS: in-flight account change discards stale receipt")

        for result: Result<String, Error> in [
            .failure(URLError(.timedOut)), .failure(APIError.emptyResponse(statusCode: 200)),
            .success(#"{"code":200,"success":false}"#), .success("{}")
        ] {
            client.receipts = [result]
            let before = client.writes.count
            await second.play(a)
            second.engine.advance()
            await settle(restarted)
            restarted.resumePending()
            await settle(restarted)
            precondition(restarted.issue == .unconfirmed && client.writes.count == before + 1)
        }
        client.receipts = [.success(#"{"code":301}"#)]
        await second.play(b)
        second.engine.advance()
        await settle(restarted)
        precondition(restarted.issue == .rejected)
        print("PASS: timeout, empty/negative/malformed receipt and login rejection visible without duplicate writes")

        // Drive the fake deck with decoded frame counts of a synthetic impulse.
        var signal = [Int16](repeating: 0, count: 16_000)
        signal[0] = 1
        let before = client.writes.count
        client.receipts = [.failure(URLError(.cannotConnectToHost))]
        await second.play(a, in: [a, b], sourceID: 101)
        second.engine.play()
        second.engine.tick(0, 0)
        for end in stride(from: 800, through: signal.count, by: 800) {
            let offset = Double(end) / 8_000
            second.engine.tick(offset, offset)
        }
        await settle(restarted)
        await second.playFromQueue(at: 1)
        precondition(restarted.waiting && restarted.pendingCount == 2)
        for _ in 0..<80 {
            if restarted.pendingCount == 0 { break }
            try? await Task.sleep(for: .milliseconds(100))
        }
        precondition(restarted.pendingCount == 0 && client.writes.count == before + 3)
        precondition(client.writes.suffix(3).map { $0.0 } == ["startplay", "startplay", "play"])
        precondition(client.writes.last?.1["time"] as? Int == 2)
        print("PASS: timed retry after a connection failure preserves start / duration order")

        client.receipts = [.failure(URLError(.notConnectedToInternet))]
        second.engine.advance()
        await settle(restarted)
        precondition(restarted.waiting)
        client.playbackAccountKey = "scope-D"
        let replacement = recorder()
        let count = client.writes.count
        replacement.resumePending()
        await settle(replacement)
        precondition(replacement.latestID == nil && client.writes.count == count)
        print("PASS: a new session cannot submit a previous session's offline queue")
    }
}
