import Foundation
import Observation

@MainActor
@Observable
final class PlaybackHistoryRecorder {
    enum Issue: String, Codable {
        case rejected, unconfirmed, queueFull
    }

    enum Readback {
        case idle, checking, present, missing, failed
    }

    private struct Event: Codable {
        let songID: Int
        let sourceID: Int
        let seconds: Int? // nil is startplay, otherwise play
    }

    private struct Outbox: Codable {
        let account: String
        var pending: [Event] = []
        var inFlight = false
        var issue: Issue?
        var latestID: Int?
    }

    private struct Listening {
        let start: Event
        let song: Song
        var previous: AudioPlaybackClockSample?
        var elapsed: Double = 0
    }

    private static let storageKey = "sonora.playbackHistory.outbox.v1"
    private let api: NeteaseAPI
    private let defaults: UserDefaults
    private let onRecorded: (Song) -> Void
    @ObservationIgnored private var listening: Listening?
    @ObservationIgnored private var worker: Task<Void, Never>?
    @ObservationIgnored private var retry: Task<Void, Never>?
    @ObservationIgnored private var generation = 0
    @ObservationIgnored private var revision = 0
    @ObservationIgnored private var failures = 0
    private var outbox: Outbox?
    private(set) var readback: Readback = .idle
    private(set) var waiting = false

    var issue: Issue? { outbox?.issue }
    var pendingCount: Int { (outbox?.pending.count ?? 0) + (outbox?.inFlight == true ? 1 : 0) }
    var latestID: Int? { outbox?.latestID }

    init(api: NeteaseAPI, defaults: UserDefaults = .standard,
         onRecorded: @escaping (Song) -> Void = { _ in }) {
        self.api = api
        self.defaults = defaults
        self.onRecorded = onRecorded
    }

    func resumePending() {
        #if DEBUG && targetEnvironment(simulator)
        if MeloXDesignPreview.isEnabled { return }
        #endif
        selectAccount()
        retry?.cancel()
        retry = nil
        failures = 0
        drain()
    }

    private func selectAccount() {
        let account = api.client.playbackAccountKey
        guard account != outbox?.account || account == nil else { return }
        generation += 1
        worker?.cancel()
        worker = nil
        retry?.cancel()
        retry = nil
        waiting = false
        failures = 0
        listening = nil
        readback = .idle
        outbox = nil
        guard let account else {
            defaults.removeObject(forKey: Self.storageKey)
            return
        }
        if let data = defaults.data(forKey: Self.storageKey),
           var saved = try? JSONDecoder().decode(Outbox.self, from: data),
           saved.account == account {
            if saved.inFlight {
                saved.inFlight = false
                saved.issue = .unconfirmed
            }
            outbox = saved
        } else {
            outbox = Outbox(account: account)
        }
        save()
    }

    func recordRecentPlayback(song: Song, sourceID: Int?) {
        selectAccount()
        guard outbox != nil, song.id > 0, song.musicSource == nil,
              !song.isPodcastProgram, listening == nil else { return }
        let source = [sourceID, song.album?.id].compactMap { $0 }.first { $0 > 0 } ?? 0
        let start = Event(songID: song.id, sourceID: source, seconds: nil)
        listening = Listening(start: start, song: song)
    }

    func resetClock() {
        listening?.previous = nil
    }

    func observe(_ sample: AudioPlaybackClockSample) {
        guard let current = listening else { return }
        listening?.previous = sample
        guard let prior = current.previous, prior.rate > 0, prior.rate.isFinite,
              sample.origin != .seekCompleted, sample.origin != .activeItemChanged else { return }
        let delta = sample.position - prior.position
        let interval = sample.sampledAt.timeIntervalSince(prior.sampledAt)
        // Count decoded progress, never a seek offset, pause or unplayed tail.
        guard interval > 0, delta.isFinite, delta > 0,
              delta <= interval * prior.rate + 0.15 else { return }
        // A .playing transition can be optimistic while the deck is loading.
        // Only the first advancing sample establishes a real play.
        if current.elapsed == 0 {
            guard api.client.playbackAccountKey == outbox?.account else {
                selectAccount()
                return
            }
            revision += 1
            readback = .idle
            outbox?.latestID = current.song.id
            if pendingCount == 0 { outbox?.issue = nil }
            enqueue(current.start)
            onRecorded(current.song)
        }
        listening?.elapsed += delta / max(1, prior.rate)
    }

    func finish(song: Song) {
        selectAccount()
        guard let current = listening else { return }
        listening = nil
        guard current.start.songID == song.id else { return }
        let limit = song.durationMS > 0 ? Double(song.durationMS) / 1000 : Double(Int32.max)
        let seconds = Int(min(current.elapsed, limit))
        guard seconds > 0 else { return }
        enqueue(Event(songID: song.id, sourceID: current.start.sourceID, seconds: seconds))
    }

    private func save() {
        guard let outbox, let data = try? JSONEncoder().encode(outbox) else { return }
        defaults.set(data, forKey: Self.storageKey)
    }

    private func enqueue(_ event: Event) {
        guard pendingCount < 256 else {
            outbox?.issue = .queueFull
            save()
            return
        }
        outbox?.pending.append(event)
        save()
        if !waiting { drain() }
    }

    private func drain() {
        guard worker == nil, let account = outbox?.account, pendingCount > 0 else { return }
        waiting = false
        let token = generation
        worker = Task { [weak self] in
            guard let self, self.generation == token else { return }
            defer { if self.generation == token { self.worker = nil } }
            while self.generation == token, self.api.client.playbackAccountKey == account,
                  let event = self.outbox?.pending.first {
                // No idempotency key on weblog. A crash after dispatch must not
                // replay a possibly accepted write when the app next starts.
                self.outbox?.pending.removeFirst()
                self.outbox?.inFlight = true
                self.save()
                do {
                    if let seconds = event.seconds {
                        try await self.api.recordPlaybackDuration(
                            songID: event.songID, sourceID: event.sourceID, time: seconds
                        )
                    } else {
                        try await self.api.recordRecentPlayback(songID: event.songID, sourceID: event.sourceID)
                    }
                    guard self.generation == token, self.api.client.playbackAccountKey == account else { return }
                    self.failures = 0
                } catch {
                    guard self.generation == token, self.api.client.playbackAccountKey == account else { return }
                    if Self.safeToRetry(error) {
                        self.outbox?.pending.insert(event, at: 0)
                        self.outbox?.inFlight = false
                        self.save()
                        self.scheduleRetry()
                        return
                    }
                    if case APIError.server(let code, _) = error, code != 200 {
                        self.outbox?.issue = .rejected
                    } else {
                        self.outbox?.issue = .unconfirmed
                    }
                }
                self.outbox?.inFlight = false
                self.save()
            }
        }
    }

    private static func safeToRetry(_ error: Error) -> Bool {
        if case APIError.server(429, _) = error { return true }
        guard let error = error as? URLError else { return false }
        return [.notConnectedToInternet, .cannotFindHost, .cannotConnectToHost,
                .dnsLookupFailed].contains(error.code)
    }

    private func scheduleRetry() {
        waiting = true
        let delays = [5, 30, 120, 300]
        guard failures < delays.count else { return }
        let seconds = delays[failures]
        failures += 1
        retry = Task { [weak self] in
            do { try await Task.sleep(for: .seconds(seconds)) } catch { return }
            guard !Task.isCancelled else { return }
            self?.drain()
        }
    }

    // Membership can predate this play. It never proves a ranking increment.
    func checkRecent() async {
        selectAccount()
        guard let id = latestID, readback != .checking, let account = outbox?.account else { return }
        let token = generation
        let version = revision
        readback = .checking
        let songs = try? await api.recentSongs()
        guard generation == token, revision == version,
              api.client.playbackAccountKey == account else { return }
        guard let songs else { readback = .failed; return }
        readback = songs.contains { $0.id == id } ? .present : .missing
    }
}
