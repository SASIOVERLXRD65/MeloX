import AudioStreaming
// Only Apple I/O, service and app dependencies are replaced. The production
// DJSession, preference store, analysis, Swift bridge and PCM renderer run together.
import Foundation

nonisolated struct Song: Sendable {
  var id: Int
  var name: String { "Pulse \(id)" }
  var musicSource: Int? { nil }
  var isPodcastProgram: Bool { false }
}
nonisolated struct PlaybackSource: Sendable {
  var url = URL(fileURLWithPath: "/test-signal.wav")
}
final class LibraryStore {
  var isLoggedIn = true
  var list = (1...270).map { Song(id: $0) } + [Song(id: 170)]
  var delay = false
  func contains(song: Song) -> Bool { list.contains { $0.id == song.id } }
  func favoriteSongsForPlayback() async throws -> [Song] {
    while delay { try await Task.sleep(for: .milliseconds(5)) }
    return list
  }
}
final class NeteaseAPI {
  func similarSongs(id: Int) async throws -> [Song] { [Song(id: 1), Song(id: 3), Song(id: 4)] }
  func djPlaybackSource(for song: Song) async throws -> PlaybackSource {
    if song.id == 9 { throw DJError.unavailable }
    let sources = ["01-Pulse-120", "02-Pulse-125", "03-Pulse-118", "04-NoGrid"]
    if (900000..<900004).contains(song.id) {
      return PlaybackSource(
        url: URL(fileURLWithPath: CommandLine.arguments[1])
          .appendingPathComponent(sources[song.id - 900000] + ".wav"))
    }
    return PlaybackSource()
  }
}
struct MusicSourceLibrary {
  static let shared = Self()
  func resolve(_ ref: Int) async throws -> PlaybackSource { throw DJError.unavailable }
}
struct LocalMusicLibrary {
  static let shared = Self()
  static let identifiers = Set<Int>()
  func source(for id: Int) async throws -> PlaybackSource { throw DJError.unavailable }
}
final class DownloadStore {
  func localPlaybackSource(songID: Int) -> PlaybackSource? { nil }
}
final class PlayerStore {
  let queue = [1, 9, 2, 3, 4].map { Song(id: $0) }
  var currentSong: Song? = Song(id: 1)
  var unplayedQueueIndices: [Int] { Array(1..<queue.count) }
  var isPlaying = true, isLoading = false, isListenTogetherSessionActive = false
  var autoMixTransitionProgress: Double?
  var volume = 1.0, seekRevision = 0
  var toggles = 0
  func togglePlayback() {
    isPlaying.toggle()
    toggles += 1
  }
  func estimatedProgress() -> Double { 1.75 }
}
nonisolated enum DJError: Error { case audio, busy, unavailable, changed }
actor DJLoader {
  func load(
    _ song: Song, source: PlaybackSource, cached: DJRecord?,
    progress: @escaping @MainActor @Sendable (String) -> Void
  ) async throws -> DJPrepared {
    try Task.checkCancellation()
    if (900000..<900004).contains(song.id) {
      // No model, network, AVFoundation or substitute timestamps. Use the
      // same read queue, RIFF reader and transient detector as production.
      return try await DJWork.read { token in
        guard
          let buffer = try DJWaveFile.read(source.url, check: token.check, consume: { _, _, _ in })
        else { throw DJError.unavailable }
        let wave = buffer.waveform()
        let record = DJRecord(
          id: song.id, fingerprint: source.url.lastPathComponent,
          head: DJGrid.measure(wave, tail: false, model: nil),
          tail: DJGrid.measure(wave, tail: true, model: nil))
        return DJPrepared(buffer: buffer, waveform: wave, record: record)
      }
    }
    let buffer = DJBuffer()!
    var data = [Int16](repeating: 0, count: 2 * 44100 * 20)
    for beat in 0..<40 {
      let n = beat * 44100
      for j in n..<(n + 400) { data[j] = beat % 4 == 0 ? 16000 : 6000 }
    }
    precondition(data.withUnsafeBufferPointer { buffer.append($0) })
    let wave = buffer.waveform()
    let g = DJGrid.measure(wave, tail: false, model: nil)
    let record =
      cached
      ?? DJRecord(id: song.id, fingerprint: "pulses", head: g, tail: g, key: "Am", genre: "test")
    return DJPrepared(buffer: buffer, waveform: wave, record: record)
  }
}

@MainActor final class DJOutput {
  static var current: DJOutput?
  let mixer = DJMixer()!
  init() throws {}
  var running = false
  func start(volume: Double) throws {
    Self.current = self
    running = true
  }
  func suspend() { running = false }
  func stop() { Self.current = nil }
  static func advance(_ session: DJSession, _ seconds: Double = 0.01) {
    var left = [Float](repeating: 0, count: Int(44100 * seconds))
    var right = left
    current!.mixer.render(&left, &right, frames: Int32(left.count))
    session.tick()
  }
}

@main struct SessionTests {
  @MainActor static func waitFor(_ ready: () -> Bool) async throws {
    for _ in 0..<1000 {
      if ready() { return }
      try await Task.sleep(for: .milliseconds(10))
    }
    fatalError("Session did not settle")
  }
  @MainActor static func checkDeadline() async throws {
    // Deliberately block a media worker. Timing out must not join that worker.
    let gate = DispatchSemaphore(value: 0)
    let clock = ContinuousClock()
    let start = clock.now
    do {
      _ = try await DJWork.limit(.milliseconds(100), stage: "测试 PCM") {
        try await DJWork.read { token in
          try token.onCancel { gate.signal() }
          _ = gate.wait(timeout: .now() + 3)
          return 42
        }
      }
      fatalError("Late media result reached the caller")
    } catch let deadline as DJDeadline {
      precondition(deadline.stage == "测试 PCM")
    }
    precondition(start.duration(to: clock.now) < .seconds(2))
    let waiting = Task {
      try await DJWork.limit(.seconds(10)) {
        try await Task.sleep(for: .seconds(5))
        return 1
      }
    }
    await Task.yield()
    waiting.cancel()
    do {
      _ = try await waiting.value
      fatalError("Cancellation ignored")
    } catch is CancellationError {}
    let retry = try await DJWork.limit(.seconds(2)) {
      try await DJWork.read { token in
        try token.check()
        return 7
      }
    }
    precondition(retry == 7)
    print("PASS: stalled reader timeout, explicit cancellation and successful fresh read")
  }

  @MainActor static func checkWorkspace(_ defaults: UserDefaults) async throws {
    let player = PlayerStore()
    let library = LibraryStore()
    library.isLoggedIn = false
    let workspace = DJWorkspace(
      player: player, library: library, api: NeteaseAPI(),
      downloads: DownloadStore(), defaults: defaults)
    player.currentSong = nil
    player.isPlaying = false
    let songs = [2, 3, 4, 2].map { Song(id: $0) }
    let start = DJStart(
      first: songs[0], second: songs[2], candidates: songs,
      favorites: false, manual: true)
    workspace.begin(start)
    workspace.end()
    await Task.yield()
    precondition(player.toggles == 0 && workspace.session == nil && DJOutput.current == nil)
    workspace.begin(start)
    let s = workspace.session!
    workspace.begin()
    try await waitFor { s.active || s.failure != nil }
    precondition(s.active && !s.automatic && s.sides.map { $0?.song.id } == [2, 4])
    precondition(s.queue.map(\.id) == [3] && player.currentSong == nil)
    DJOutput.advance(s, 0.2)
    precondition(!s.meters!.armed && abs(s.meters!.a.time - 0.2) < 0.001)
    let port = DJOutput.current
    s.queueOpen = true
    s.selectedDeck = 1
    s.toggle(1)
    workspace.begin(start)
    DJOutput.advance(s, 0.3)
    precondition(s.queueOpen && s.selectedDeck == 1)
    precondition(s.meters!.a.playing && s.meters!.b.playing)
    precondition(abs(s.meters!.b.time - 0.3) < 0.001)
    precondition(workspace.session === s && DJOutput.current === port)
    precondition(abs(s.meters!.a.time - 0.5) < 0.001)
    s.setCross(1)
    DJOutput.advance(s, 0.2)
    precondition(s.dominant == 1 && s.meters!.cross > 0.99)
    s.setCross(0)
    s.toggle(1)
    DJOutput.advance(s, 0.2)
    precondition(s.dominant == 0 && s.meters!.a.playing && !s.meters!.b.playing)
    precondition(abs(s.meters!.b.time - 0.5) < 0.001)
    print("PASS: independent A/B clocks, crossfader dominance and deck focus across entry points")
    precondition(!s.canLoadManual(0) && s.canLoadManual(1))
    s.loadManual(Song(id: 3), side: 1)
    try await waitFor { s.loadingSide == nil }
    DJOutput.advance(s, 0.1)
    precondition(s.sides[1]?.song.id == 3 && s.meters!.a.playing && !s.meters!.b.playing)
    let retained = s.sides[1]?.song.id
    s.loadManual(Song(id: 9), side: 1)
    try await waitFor { s.loadingSide == nil }
    DJOutput.advance(s, 0.1)
    precondition(s.sides[1]?.song.id == retained && s.meters!.a.playing && s.note.contains("原轨道已保留"))
    print("PASS: manual deck replacement and failed load preserve the other playing deck")
    let renderer = port!.mixer
    for i in 0...1 { s.scratch(true, target: 0.5, side: i) }
    var accepted = 0
    while renderer.set(.mix(DJStrip())) { accepted += 1 }
    precondition(accepted == 238)
    s.pause()
    DJOutput.advance(s)
    precondition(s.paused && !s.meters!.a.scratching && !s.meters!.b.scratching)
    s.pause()
    DJOutput.advance(s)
    // Saturate even the reserve. A queued touch-up must be retried by tick.
    s.scratch(true, target: 0.5, side: 0)
    while renderer.set(.play(false), on: 1) {}
    s.releasePlatters()
    DJOutput.advance(s)
    precondition(s.meters!.a.scratching)
    DJOutput.advance(s)
    precondition(!s.meters!.a.scratching)
    print("PASS: both scratch releases and pause under saturation, retry after full command queue")
    s.mode(true)
    DJOutput.advance(s, 0.1)
    precondition(s.automatic && s.meters!.armed)
    workspace.end()
    precondition(player.toggles == 0 && DJOutput.current == nil)
    player.currentSong = Song(id: 1)
    player.isPlaying = true
    let original = player.queue.map(\.id)
    workspace.begin(
      DJStart(
        first: songs[0], second: Song(id: 9), candidates: songs,
        favorites: false, manual: true))
    try await waitFor { workspace.session?.failure != nil }
    workspace.end()
    precondition(player.isPlaying && player.toggles == 0)
    workspace.begin(start)
    try await waitFor { workspace.session?.active == true }
    DJOutput.advance(workspace.session!)
    precondition(!player.isPlaying && workspace.session!.meters!.a.time < 0.02)
    workspace.end()
    precondition(player.isPlaying && player.toggles == 2 && player.currentSong?.id == 1)
    precondition(player.queue.map(\.id) == original)
    workspace.begin(start)
    player.seekRevision += 1
    try await waitFor { workspace.session?.failure != nil }
    workspace.end()
    precondition(player.isPlaying && player.toggles == 2)
    print(
      "PASS: empty player, explicit A/B, shared session clock, cancel, unavailable B, seek and restore"
    )
  }

  @MainActor static func checkFourFiles(_ defaults: UserDefaults) async throws {
    let player = PlayerStore()
    player.currentSong = nil
    player.isPlaying = false
    let library = LibraryStore()
    library.isLoggedIn = false
    let workspace = DJWorkspace(
      player: player, library: library, api: NeteaseAPI(),
      downloads: DownloadStore(), defaults: defaults)
    let songs = (900000..<900004).map { Song(id: $0) }
    workspace.begin(
      DJStart(
        first: songs[0], second: songs[1], candidates: songs,
        favorites: false, manual: false))
    let session = workspace.session!
    try await waitFor { session.active || session.failure != nil }
    precondition(session.active)
    let output = DJOutput.current!
    var observedBlends = Set<Int>()
    var next = 0
    // Render faster than wall clock. Let the actual loader and observer
    // replenish each deck before advancing the next virtual output block.
    for _ in 0..<500 {
      DJOutput.advance(session, 0.25)
      let meters = session.meters!
      if meters.blending { observedBlends.insert(meters.handoffs) }
      if meters.handoffs > next {
        next += 1
        precondition(meters.handoffs == next)
        precondition(session.sides[next % 2]?.song.id == songs[next].id)
        precondition(meters[next % 2].playing)
        if next == 3 { break }
        try await waitFor { session.loadingSide == nil }
        precondition(session.sides[1 - next % 2]?.song.id == songs[next + 1].id)
      }
    }
    precondition(next == 3 && observedBlends == [0, 1])
    precondition(workspace.session === session && DJOutput.current === output)
    precondition(player.currentSong == nil && player.toggles == 0 && session.queue.isEmpty)
    workspace.end()
    print(
      "PASS: empty-player Auto DJ, four generated WAVs, two measured blends, no-grid handoff on one renderer"
    )
  }

  @MainActor static func main() async throws {
    try await checkDeadline()
    let suite = UUID().uuidString
    let defaults = UserDefaults(suiteName: suite)!
    defer { defaults.removePersistentDomain(forName: suite) }
    try await checkFourFiles(defaults)
    defaults.removePersistentDomain(forName: suite)
    try await checkWorkspace(defaults)
    defaults.removePersistentDomain(forName: suite)
    let url = FileManager.default.temporaryDirectory.appendingPathComponent(suite)
    try Data([42]).write(to: url)
    defer { try? FileManager.default.removeItem(at: url) }
    let cache = DJLocalCache(budget: 1024)
    let pcm = DJBuffer(reserving: 100)!
    let signal = [Int16](repeating: 900, count: 200)
    precondition(signal.withUnsafeBufferPointer { pcm.append($0) })
    let stamp = DJFileStamp(url: url, id: 42)!
    let record = DJRecord(id: 42, fingerprint: "clip", head: nil, tail: nil)
    await cache.put(stamp, buffer: pcm.sharedCopy()!, waveform: pcm.waveform(), fingerprint: "clip")
    precondition(!signal.withUnsafeBufferPointer { pcm.append($0) })
    let a = await cache.get(stamp, record: record)
    let b = await cache.get(stamp, record: record)
    let m = DJMixer()!
    precondition(m.mount(0, a!.buffer) && m.mount(1, b!.buffer))
    try Data([42, 43]).write(to: url)
    let changed = await cache.get(DJFileStamp(url: url, id: 42)!, record: record)
    await cache.clear()
    let evicted = await cache.get(stamp, record: record)
    precondition(changed == nil && evicted == nil)
    m.set(.play(true))
    var l = [Float](repeating: 0, count: 128)
    var r = l
    m.render(&l, &r, frames: 128)
    precondition(l.max()! > 0)
    print("PASS: immutable PCM, shared mounts, changed file miss, memory eviction while rendering")
    let player = PlayerStore()
    func session(_ library: LibraryStore? = nil) -> DJSession {
      DJSession(
        player: player, library: library ?? LibraryStore(), api: NeteaseAPI(),
        downloads: DownloadStore(),
        defaults: defaults)
    }
    let cancelled = session()
    cancelled.prepare()
    cancelled.stop()
    await Task.yield()
    precondition(player.isPlaying && player.toggles == 0)
    let s = session()
    s.prepare()
    try await waitFor { s.active }
    DJOutput.advance(s)
    precondition(!player.isPlaying && player.toggles == 1 && s.meters!.armed)
    precondition(s.sides[1]!.song.id == 2 && s.queue.map(\.id) == [3, 4])
    precondition(abs(s.meters!.a.time - 1.76) < 0.0001)
    s.select(.favorites)
    try await waitFor { s.queue.count > 250 }
    precondition(s.queue.contains { $0.id == 270 } && Set(s.queue.map(\.id)).count == s.queue.count)
    precondition(!s.queue.contains { $0.id == 1 || $0.id == 2 || $0.id == 9 })
    try await waitFor { s.cached(4)?.tempo != nil && s.analyzingID == nil }
    precondition(s.cached(5) == nil && s.cached(270) == nil)
    var testSide = s.sides[0]!
    testSide.record = DJRecord(id: 1, fingerprint: "intro", head: nil, tail: nil)
    testSide.record.middle = DJGrid(bpm: 95, anchor: 46)
    precondition(testSide.grid(at: 0) == nil && testSide.tempo(at: 0)?.bpm == 95)
    precondition(testSide.record.start == nil && testSide.record.end == nil)
    print("PASS: two candidate limit and center-only BPM without inventing intro phase")
    s.select(.smart)
    DJOutput.advance(s, 16.5)
    try await waitFor { s.sides[0]?.song.id == 3 }
    DJOutput.advance(s)
    precondition(s.dominant == 1 && s.meters!.armed)
    DJOutput.advance(s, 12)
    try await waitFor { s.sides[1]?.song.id == 4 }
    DJOutput.advance(s)
    precondition(s.dominant == 0 && s.meters!.handoffs == 2)
    s.mode(false)
    s.cue(0)
    for i in 0..<8 { s.cue(0, pad: i) }
    s.correct(0, bpm: 122, anchor: 0.1)
    s.seek(2, 0)
    DJOutput.advance(s)
    for beats in [16, 8, 4] {
      s.loop(beats, side: 0)
      DJOutput.advance(s)
      precondition(s.sides[0]!.loopBeats == beats)
      let rendered = s.meters!.a.loopEnd - s.meters!.a.loopStart
      precondition(abs(rendered - Double(beats) * 60 / 122) < 1e-6)
    }
    s.cue(0, pad: 5)
    DJOutput.advance(s)
    precondition(abs(s.meters!.a.time - s.sides[0]!.record.pads[5]! - 0.01) < 0.001)
    s.scratch(true, target: 1, side: 0)
    s.scratch(true, target: 2, side: 1)
    s.mode(true)
    s.scratch(false, target: 1, side: 0)
    DJOutput.advance(s, 0.05)
    precondition(s.automatic && s.meters!.armed && s.meters!.a.time > 1.04)
    s.stop()
    precondition(player.isPlaying && player.toggles == 2 && player.queue.count == 5)
    let restored = session().cached(3)!
    precondition(restored.manual?.bpm == 122 && restored.pads.count == 8 && restored.cue != nil)
    player.isPlaying = false
    let paused = session()
    paused.prepare()
    try await waitFor { paused.active }
    paused.stop()
    precondition(!player.isPlaying && player.toggles == 2)
    let likes = LibraryStore()
    likes.list = [401, 402, 403, 401].map { Song(id: $0) }
    likes.delay = true
    let x = session(likes)
    x.prepare()
    try await waitFor { x.active }
    DJOutput.advance(x)
    precondition(x.meters!.armed && x.standby == 1 && x.sides[1]?.song.id == 2)
    x.select(.favorites)
    DJOutput.advance(x)
    precondition(!x.meters!.armed && x.standby == nil && x.sides[1] == nil && x.meters!.a.playing)
    precondition(x.queue.isEmpty && x.source == .favorites)
    likes.delay = false
    try await waitFor { x.loadingSide == nil && x.sides[1]?.song.id == 401 }
    DJOutput.advance(x)
    precondition(x.meters!.armed && x.sides[0]?.song.id == 1 && x.queue.map(\.id) == [402, 403])
    DJOutput.advance(x, 10.5)
    precondition(x.meters!.blending)
    x.select(.smart)
    DJOutput.advance(x, 0.2)
    precondition(x.meters!.blending && x.sides[1]?.song.id == 401)
    precondition(x.queue.contains { $0.id == 2 })  // unplayed standby did not enter history
    DJOutput.advance(x, 7)
    try await waitFor { x.sides[0]?.song.id != 1 && x.loadingSide == nil }
    DJOutput.advance(x)
    precondition(x.dominant == 1 && x.meters!.armed && x.meters!.handoffs == 1)
    precondition([2, 3, 4].contains(x.sides[0]!.song.id))
    precondition(!x.queue.contains { [1, 401, 402, 403].contains($0.id) })
    // Manual mode preserves user choices. On return to Auto DJ the waiting
    // track must be drawn from the active source, even under a master pause.
    x.mode(false)
    x.pause()
    DJOutput.advance(x)
    let waiting = x.sides[0]!.song.id
    x.select(.favorites)
    try await waitFor { x.queue.count == 2 }
    precondition(x.sides[0]?.song.id == waiting)
    let before = x.meters!.b.time
    x.mode(true)
    DJOutput.advance(x)
    try await waitFor { x.sides[0]?.song.id == 402 }
    DJOutput.advance(x)
    precondition(x.meters!.armed && x.paused && x.meters!.b.time == before)
    likes.list = []
    x.select(.favorites)
    DJOutput.advance(x)
    try await waitFor { x.queueNote.contains("0 首") }
    precondition(!x.meters!.armed && x.sides[0] == nil && x.queue.isEmpty)
    likes.delay = true
    x.select(.favorites)
    x.select(.smart)
    likes.delay = false
    try await waitFor { x.loadingSide == nil && x.sides[0] != nil }
    DJOutput.advance(x)
    precondition(x.source == .smart && x.meters!.armed && x.queue.contains { $0.id == 4 })
    x.stop()
    precondition(!player.isPlaying && player.toggles == 2)
    print(
      "PASS: delayed, empty and cancelled favorites, standby switch, live blend and manual-to-auto")
    likes.list = [501, 502].map { Song(id: $0) }
    let manual = session(likes)
    manual.prepare()
    try await waitFor { manual.active }
    DJOutput.advance(manual)
    manual.select(.favorites)
    try await waitFor { manual.queue.first?.id == 501 }
    DJOutput.advance(manual)
    precondition(manual.loadingSide == 1)
    manual.cancelLoad()
    precondition(manual.canLoadNext && manual.sides[1] == nil)
    manual.loadNext()
    try await waitFor { manual.sides[1]?.song.id == 501 }
    DJOutput.advance(manual)
    precondition(manual.standby == 1 && !manual.canLoadNext && manual.meters!.armed)
    manual.mode(false)
    manual.tutorial = 0
    manual.toggle(0)
    DJOutput.advance(manual)
    precondition(manual.tutorial == 1 && !manual.meters!.a.playing)
    manual.scratch(true, target: 0.5, side: 0)
    DJOutput.advance(manual)
    precondition(manual.tutorial == 1 && manual.meters!.a.scratching)
    manual.scratch(false, target: 0.5, side: 0)
    DJOutput.advance(manual)
    precondition(manual.tutorial == 2 && !manual.meters!.a.scratching)
    manual.cue(0, pad: 8)
    precondition(manual.tutorial == 2)
    manual.cue(0, pad: 7)
    precondition(manual.tutorial == 3 && manual.sides[0]!.record.pads[7] == 0.5)
    manual.setCross(manual.cross)
    precondition(manual.tutorial == 3)
    manual.toggle(1)
    manual.setCross(1)
    DJOutput.advance(manual, 0.1)
    precondition(manual.tutorial == nil && manual.dominant == 1 && manual.meters!.cross == 1)
    manual.stop()
    print("PASS: stop/retry loading, 4/8/16 rendered loops, tutorial and dominant clock")
    player.isPlaying = true
    let interruption = session()
    interruption.prepare()
    try await waitFor { interruption.active }
    DJOutput.advance(interruption)
    interruption.mode(false)
    interruption.scratch(true, target: 3, side: 0)
    interruption.interrupt()
    DJOutput.advance(interruption)
    precondition(interruption.paused && interruption.interrupted)
    interruption.pause()
    DJOutput.advance(interruption, 0.12)
    precondition(abs(interruption.meters!.a.time - 3.12) < 0.001)
    DJOutput.current?.running = false
    interruption.tick()
    precondition(interruption.paused && interruption.interrupted)
    player.seekRevision += 1
    interruption.tick()
    precondition(!interruption.active && !player.isPlaying && player.toggles == 3)
    print("PASS: simultaneous platter release, interruption, seek takeover")
    print(
      "PASS: DJSession cancellation, failed source skip, full favorites, queue refill, cue persistence, transport restore"
    )
  }
}
