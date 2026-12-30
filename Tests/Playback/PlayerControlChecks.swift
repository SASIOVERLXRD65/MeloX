import Foundation

// Tools/Tests/test_player_controls.py injects the production PlayerStore actions.
// PlaybackQueue, SmartShuffle, MusicQuality and the control actions are real.
enum L10n { static func string(_ key: String) -> String { key } }
struct Song {
    struct Credit { let id: Int }
    let id: Int
    var artists: [Credit] = []
    var album: Credit?
    var musicSource: String?
    let isPodcastProgram = false
    var isCloudUpload = false
}
enum LocalMusicLibrary { static let identifiers = Int.min / 2 ..< Int.min / 4 }
struct PlaybackIssue { init(song: Song, error: Error) {} }

@MainActor final class API {
    struct Client { var playbackAccountKey: String? }
    var client = Client()
    var isCellularData = false
    var pending: CheckedContinuation<[Song], Never>?
    var requests = 0
    func similarSongs(id: Int) async throws -> [Song] {
        requests += 1
        return await withCheckedContinuation { pending = $0 }
    }
}

@MainActor final class Store {
    let api = API()
    struct Settings {
        var cellularQuality = MusicQuality.standard
        var quality = MusicQuality.standard
    }
    var settings = Settings()
    var effectivePlaybackQuality: MusicQuality? = .standard
    var currentSongAudioAvailability = SongAudioAvailability.unknown
    var isResolvingCurrentSongAudioAvailability = false
    var isUsingDownloadedSource = false
    var isAutoplayEnabled = true
    var isPrivateRoaming = false
    var roamingSession: UUID?
    var autoplayRecommendations: (generation: Int, account: String?, task: Task<[Song], Error>)?
    var repeatMode: RepeatMode = .off
    var playbackQueue = PlaybackQueue()
    var currentSong: Song? { playbackQueue.currentSong }
    var isLoading = false
    var isPlaying = true
    var currentLoadShouldAutoplay = true
    var isWaitingForQueueContinuation = false
    var loadGeneration = 0
    var seekRevision = 0
    var playbackIssue: PlaybackIssue?
    var hasRecordedCurrentStart = false
    enum Command { case play, pause }
    var onListenTogetherTransport: ((Command, Int?) -> Void)?
    struct NowPlaying {
        var index: Int?
        var count: Int?
        mutating func updateQueue(index: Int, count: Int) {
            self.index = index
            self.count = count
        }
    }
    var nowPlayingSession = NowPlaying()
    var onListenTogetherQueueEdit: (() -> Void)?
    var cancellations = 0
    var preparations = 0
    var saves = 0
    func cancelAutoMixPreparation() { cancellations += 1 }
    func prepareAutoMixIfNeeded() { preparations += 1 }
    var loaded: (autoplay: Bool, position: Double)?
    var engine: Store { self }
    var currentPlaybackTime: Double? = 24
    var hasCurrentItem = true

    init() { playbackQueue.replace(with: [Song(id: 1)], startingAt: 0) }
    func estimatedProgress() -> Double { 42 }
    func loadCurrentSong(autoplay: Bool, startAt: Double = 0, reportsToRoom: Bool = false) async {
        loadGeneration += 1
        loaded = (autoplay, startAt)
    }
    var deckPlayCalls = 0
    func play() {
        deckPlayCalls += 1
        isPlaying = !isLoading
    }
    func seek(to position: Double) {}
    func pause() { isPlaying = false }
    func persistSnapshot() { saves += 1 }
    func updateNowPlayingState() {}
    func recordCurrentPlayback() {}
    var stoppedAtEnd = false
    func stopAtQueueEnd() { stoppedAtEnd = true }
    func finishCurrentTrack() async {
        isPlaying = false // the deck publishes its final paused state before EOF
        await handlePlaybackEnded()
    }
    func loadRoamingPage() async throws { fatalError() }
    func retry() async { fatalError() }
    func prefetch() async { await appendAutoplayRecommendationsIfNeeded() }
    // PLAYER_ACTIONS
}

@main struct PlayerControlChecks {
    @MainActor static func main() async {
        let buffering = Store()
        buffering.isLoading = true
        buffering.isPlaying = false
        buffering.togglePlayback()
        precondition(!buffering.currentLoadShouldAutoplay, "Pause must work during buffering")
        buffering.togglePlayback()
        precondition(buffering.currentLoadShouldAutoplay)
        print("PASS: pause and resume while buffering")

        let stream = Store()
        stream.currentSongAudioAvailability = try! JSONDecoder().decode(
            SongAudioAvailability.self, from: Data(#"{"l":{"br":128000},"sq":{"br":1411200}}"#.utf8)
        )
        precondition(stream.availablePlaybackQualities == [.standard, .lossless])
        stream.selectPlaybackQuality(.lossless)
        stream.togglePlayback()
        stream.seekRevision += 1
        while stream.loaded == nil { await Task.yield() }
        precondition(stream.loaded?.autoplay == false && stream.loaded?.position == 42)
        let offline = Store()
        offline.isUsingDownloadedSource = true
        precondition(offline.availablePlaybackQualities.isEmpty)
        offline.selectPlaybackQuality(.high, forCellularData: false)
        let local = Store()
        local.playbackQueue.replace(with: [Song(id: LocalMusicLibrary.identifiers.lowerBound)], startingAt: 0)
        precondition(local.availablePlaybackQualities.isEmpty)
        local.selectPlaybackQuality(.lossless, forCellularData: false)
        let otherNetwork = Store()
        otherNetwork.selectPlaybackQuality(.high, forCellularData: true)
        let fallback = Store()
        fallback.settings.quality = .lossless
        fallback.selectPlaybackQuality(.lossless)
        let latest = Store()
        latest.selectPlaybackQuality(.high)
        latest.selectPlaybackQuality(.lossless)
        while latest.loaded == nil || fallback.loaded == nil { await Task.yield() }
        precondition(fallback.loadGeneration == 1, "The preferred quality can be retried after fallback")
        precondition(latest.settings.quality == .lossless && latest.loadGeneration == 1)
        precondition(latest.loaded?.autoplay == true && latest.loaded?.position == 24)
        precondition(offline.loaded == nil && offline.settings.quality == .high)
        precondition(local.loaded == nil && local.settings.quality == .lossless)
        precondition(otherNetwork.loaded == nil && otherNetwork.settings.cellularQuality == .high)
        print("PASS: quality changes respect pause, seek, offline playback and network preference")

        let changed = Store()
        let staleNext = Task { await changed.next() }
        while changed.api.pending == nil { await Task.yield() }
        changed.playbackQueue.replace(with: [Song(id: 2), Song(id: 3)], startingAt: 0)
        await changed.playFromQueue(at: 0)
        changed.api.pending?.resume(returning: [Song(id: 4)])
        await staleNext.value
        precondition(changed.currentSong?.id == 2 && changed.queue.map(\.id) == [2, 3])
        print("PASS: a delayed autoplay response cannot modify or skip a newly selected queue")

        let paused = Store()
        let pendingNext = Task { await paused.next() }
        while paused.api.pending == nil { await Task.yield() }
        paused.togglePlayback()
        paused.api.pending?.resume(returning: [Song(id: 2)])
        await pendingNext.value
        precondition(paused.loaded == nil && paused.currentSong?.id == 1,
                     "A delayed autoplay response must respect a later pause")

        let end = Store()
        let first = Task { await end.prefetch() }
        while end.api.pending == nil { await Task.yield() }
        Task { @MainActor in
            end.api.pending?.resume(returning: [Song(id: 1), Song(id: 2), Song(id: 2)])
        }
        await end.next()
        await first.value
        precondition(end.api.requests == 1 && end.queue.map(\.id) == [1, 2])
        precondition(end.currentSong?.id == 2)
        end.repeatMode = .all
        precondition(end.upcomingQueueIndices == [0])
        await end.next()
        precondition(end.currentSong?.id == 1)
        print("PASS: coalesced next, deduplicated recommendations and repeat-all wraparound")

        let eof = Store()
        let finishing = Task { await eof.finishCurrentTrack() }
        while eof.api.pending == nil { await Task.yield() }
        precondition(eof.playbackRequested && eof.isLoading)
        eof.togglePlayback()
        precondition(!eof.playbackRequested)
        eof.togglePlayback()
        precondition(eof.playbackRequested && eof.deckPlayCalls == 0)
        eof.togglePlayback()
        eof.api.pending?.resume(returning: [Song(id: 2)])
        await finishing.value
        precondition(eof.currentSong?.id == 1 && eof.loaded == nil && !eof.isLoading && eof.stoppedAtEnd)
        await eof.next()
        precondition(eof.currentSong?.id == 2)
        print("PASS: EOF can pause and resume intent without replaying the finished deck, then play the queued recommendation")

        let account = Store()
        account.api.client.playbackAccountKey = "first-user"
        let oldResponse = Task { await account.finishCurrentTrack() }
        while account.api.pending == nil { await Task.yield() }
        account.api.client.playbackAccountKey = "second-user"
        account.api.pending?.resume(returning: [Song(id: 2)])
        await oldResponse.value
        precondition(account.queue.map(\.id) == [1] && account.loaded == nil && !account.isLoading)
        for song in [Song(id: -1), Song(id: 100, musicSource: "plugin"), Song(id: 101, isCloudUpload: true)] {
            let unsupported = Store()
            unsupported.playbackQueue.replace(with: [song], startingAt: 0)
            await unsupported.finishCurrentTrack()
            precondition(unsupported.api.requests == 0 && unsupported.stoppedAtEnd && !unsupported.isLoading)
        }
        print("PASS: old-account responses and recommendation requests for local, plugin and private cloud tracks are excluded")

        let queueEdit = Store()
        queueEdit.isAutoplayEnabled = false
        var publishes = 0
        queueEdit.onListenTogetherQueueEdit = { publishes += 1 }
        queueEdit.playbackQueue.replace(with: [1, 2, 3, 2, 4].map { Song(id: $0) },
                                        startingAt: 2, shuffleOrder: [0, 1, 2, 4, 3])
        queueEdit.removeUpcomingQueueItem(at: 2, songID: 3)
        queueEdit.removeUpcomingQueueItem(at: 4, songID: 2)
        queueEdit.removeUpcomingQueueItem(at: 1, songID: 2)
        precondition(publishes == 0 && queueEdit.cancellations == 0 && queueEdit.saves == 0)
        queueEdit.removeUpcomingQueueItem(at: 3, songID: 2)
        precondition(queueEdit.queue.map(\.id) == [1, 2, 3, 4])
        queueEdit.repeatMode = .all
        queueEdit.removeUpcomingQueueItem(at: 0, songID: 1)
        precondition(queueEdit.currentSong?.id == 3 && queueEdit.currentIndex == 1)
        precondition(queueEdit.playbackQueue.persistedShuffleOrder == [0, 1, 2])
        precondition(queueEdit.upcomingQueueIndices == [2, 0])
        precondition(queueEdit.nowPlayingSession.index == 1 && queueEdit.nowPlayingSession.count == 3)
        precondition(queueEdit.loadGeneration == 0 && queueEdit.isPlaying)
        queueEdit.addToPlaybackQueue(Song(id: 5))
        precondition(queueEdit.nowPlayingSession.count == 4 && publishes == 3)
        precondition(queueEdit.cancellations == 3 && queueEdit.preparations == 3 && queueEdit.saves == 3)
        await queueEdit.next()
        precondition(queueEdit.currentSong?.id == 4)
        print("PASS: queue menu action removes the selected occurrence, preserves the current track and follows shuffle order")

        let linear = Store()
        linear.playbackQueue.replace(with: [1, 2, 3].map { Song(id: $0) }, startingAt: 0)
        linear.removeUpcomingQueueItem(at: 1, songID: 2)
        await linear.next()
        precondition(linear.currentSong?.id == 3 && !linear.playbackQueue.isShuffled)
        print("PASS: next skips a removed entry in a normal queue")
    }
}
