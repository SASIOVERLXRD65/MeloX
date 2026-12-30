import AudioStreaming
import Foundation
import Observation

struct DJSide {
  let song: Song
  let waveform: [Float]
  let duration: Double
  var record: DJRecord
  var loopBeats = 0

  // Tempo is useful outside the observation window. Phase is not portable.
  func tempo(at time: Double) -> DJGrid? {
    grid(at: time) ?? record.middle ?? (time < duration / 2 ? record.head : record.tail)
      ?? record.tempo
  }

  func grid(at time: Double) -> DJGrid? {
    if record.manual != nil { return record.manual }
    if time <= 32 { return record.head }
    if time >= duration - 32 { return record.tail }
    // Do not extrapolate through a tempo change.
    guard let a = record.head, let b = record.tail, a.reliable, b.reliable,
      abs(a.bpm - b.bpm) < 0.1,
      abs((b.anchor - a.anchor).remainder(dividingBy: a.bar)) < 0.05
    else { return nil }
    return a
  }
}

/// An explicit load starts at the beginning. The player shortcut instead
/// joins the current transport at the latest ordinary playback position.
struct DJStart {
  let first: Song
  let second: Song?
  let candidates: [Song]
  let favorites: Bool
  let manual: Bool
}

/// All scenes and presentation routes share one output. A view disappearing
/// (including tab changes, rotation and entering full screen) never stops it.
@MainActor @Observable final class DJWorkspace {
  private let player: PlayerStore
  private let library: LibraryStore
  private let api: NeteaseAPI
  private let downloads: DownloadStore
  private(set) var session: DJSession?
  private let defaults: UserDefaults

  init(
    player: PlayerStore, library: LibraryStore, api: NeteaseAPI, downloads: DownloadStore,
    defaults: UserDefaults = .standard
  ) {
    self.defaults = defaults
    self.player = player
    self.library = library
    self.api = api
    self.downloads = downloads
  }

  func begin(_ selection: DJStart? = nil) {
    guard session == nil else { return }
    let owner = DJSession(
      player: player, library: library, api: api, downloads: downloads, defaults: defaults)
    session = owner
    owner.prepare(selection)
  }

  func end() {
    session?.stop()
    session = nil
  }
}

@MainActor @Observable final class DJSession {
  enum Source: String, CaseIterable {
    case smart = "智能推荐"
    case favorites = "我的喜欢"
  }
  let player: PlayerStore
  private let library: LibraryStore
  private let api: NeteaseAPI
  private let downloads: DownloadStore
  @ObservationIgnored private var loader = DJLoader()
  @ObservationIgnored private var requestID = UUID()
  @ObservationIgnored private var started = ProcessInfo.processInfo.systemUptime
  private(set) var stageBegan = Date()
  private let defaults: UserDefaults
  private let storageKey = "sonora.dj.grids.v1"
  private var catalog: DJCatalog
  private var output: DJOutput?
  @ObservationIgnored private var prepareTask: Task<Void, Never>?
  @ObservationIgnored private var queueTask: Task<Void, Never>?
  @ObservationIgnored private var previewTask: Task<Void, Never>?
  @ObservationIgnored private var previewID = UUID()
  private(set) var analyzingID: Int?
  private(set) var previewFailures = Set<Int>()
  @ObservationIgnored private var polling: Task<Void, Never>?
  private var resumeID: Int?
  private var originalID: Int?
  private var resumeAllowed = false
  private var originalSeek = 0
  @ObservationIgnored private var touches = [Int: Double]()
  @ObservationIgnored private var pendingReleases = [Int: Double]()
  private var seen = Set<Int>()
  private var skipped = Set<Int>()
  private var smart = [Song]()
  private var favorites: [Song]?
  private var handoffs = 0
  private var retirement: (side: Int, acknowledgement: UInt32)?
  private var retryRetirement = false
  private var lead = 0

  private(set) var active = false
  private(set) var paused = false
  private(set) var automatic = true
  private(set) var status = "正在检查音源" {
    didSet {
      stageBegan = Date()
      trace(status)
    }
  }
  // Only synthetic simulator runs write a trace, never user paths or account details.
  private func trace(_ event: String) {
    #if DEBUG && targetEnvironment(simulator)
      guard MeloXDesignPreview.usesDJSignals else { return }
      let now = ProcessInfo.processInfo.systemUptime
      let line = String(format: "[DJ %.3f +%.3fs] ", now, now - started) + event + "\n"
      print(line, terminator: "")
      let url = URL.cachesDirectory.appendingPathComponent("SonoraDJ-steps.log")
      if let file = try? FileHandle(forWritingTo: url) {
        defer { try? file.close() }
        _ = try? file.seekToEnd()
        try? file.write(contentsOf: Data(line.utf8))
      } else {
        try? Data(line.utf8).write(to: url)
      }
    #endif
  }
  private(set) var failure: String?
  private(set) var note = ""
  private(set) var queueNote = ""
  private(set) var loadingSide: Int?
  private(set) var source = Source.smart
  private(set) var queue = [Song]()
  private(set) var sides: [DJSide?] = [nil, nil]
  private(set) var meters: DJSnapshot?
  private(set) var strips = [DJStrip(), DJStrip()]
  private(set) var cross: Float = 0
  // Preserve the work surface across compact/regular and full-screen routes.
  var selectedDeck = 0
  var queueOpen = false
  var tutorial: Int?
  var dominant: Int { meters?.dominant ?? 0 }
  var standby: Int? {
    guard automatic, retirement == nil, !retryRetirement, loadingSide == nil,
      let state = meters, state.armed, state.handoffs == handoffs,
      state[1 - lead].loaded, sides[1 - lead] != nil
    else { return nil }
    return 1 - lead
  }
  var canLoadNext: Bool {
    guard active, automatic, retirement == nil, !retryRetirement, loadingSide == nil,
      meters?.armed != true, !queue.isEmpty, !interrupted
    else { return false }
    if let song = sides[1 - lead]?.song { return seen.contains(song.id) }
    return true
  }
  var localQueueOnly: Bool {
    source == .smart && recommendationID(for: sides[dominant]?.song) == nil
  }
  var interrupted = false
  private var canRecommend: Bool {
    #if DEBUG && targetEnvironment(simulator)
      if MeloXDesignPreview.isEnabled { return false }
    #endif
    return library.isLoggedIn
  }
  private func recommendationID(for song: Song?) -> Int? {
    guard canRecommend, let song, song.id > 0, song.musicSource == nil,
      !LocalMusicLibrary.identifiers.contains(song.id)
    else { return nil }
    return song.id
  }
  private var mixer: DJMixer? { output?.mixer }

  init(
    player: PlayerStore, library: LibraryStore, api: NeteaseAPI, downloads: DownloadStore,
    defaults: UserDefaults = .standard
  ) {
    self.player = player
    self.library = library
    self.api = api
    self.downloads = downloads
    self.defaults = defaults
    catalog =
      defaults.data(forKey: storageKey).flatMap {
        try? JSONDecoder().decode(DJCatalog.self, from: $0)
      } ?? DJCatalog()
  }

  func prepare(_ selection: DJStart? = nil) {
    guard prepareTask == nil, !active else { return }
    guard let current = selection?.first ?? player.currentSong else {
      failure = "当前没有可装入的歌曲。"
      return
    }
    started = ProcessInfo.processInfo.systemUptime
    trace("开始准备")
    originalID = player.currentSong?.id
    originalSeek = player.seekRevision
    let originallyPlaying = player.isPlaying
    smart = player.unplayedQueueIndices.compactMap {
      player.queue.indices.contains($0) ? player.queue[$0] : nil
    }
    if let selection {
      automatic = !selection.manual
      if selection.favorites {
        favorites = selection.candidates
        source = .favorites
      } else {
        smart = selection.candidates
      }
    }
    prepareTask = Task { [weak self] in
      guard let self else { return }
      do {
        let first = try await load(current, side: 0)
        try Task.checkCancellation()
        status = "正在配置双轨输出"
        let port = try DJOutput()
        output = port
        try install(first, song: current, side: 0)
        rebuild()
        let requestedRecommendation =
          automatic && source == .smart && selection?.second == nil
          && queue.isEmpty && recommendationID(for: current) != nil
        if requestedRecommendation {
          status = "正在匹配下一首"
          let extra = try? await DJWork.limit(.seconds(12)) { [api] in
            try await api.similarSongs(id: current.id)
          }
          try Task.checkCancellation()
          appendRecommendations(extra ?? [])
          rebuild()
        }
        if let second = selection?.second {
          guard second.id != current.id else { throw DJError.unavailable }
          let prepared = try await load(second, side: 1)
          try Task.checkCancellation()
          try install(prepared, song: second, side: 1)
        } else if automatic {
          try await fill(side: 1)
        }
        try Task.checkCancellation()
        guard player.currentSong?.id == originalID, player.seekRevision == originalSeek,
          player.isPlaying == originallyPlaying, !player.isLoading,
          !player.isListenTogetherSessionActive, player.autoMixTransitionProgress == nil
        else { throw DJError.changed }
        // Start a silent engine first. Cancellation or an unavailable route leaves the player alone.
        status = "正在启动音频输出"
        try port.start(volume: player.volume)
        let position = selection == nil ? player.estimatedProgress() : 0
        if player.isPlaying, let originalID {
          resumeID = originalID
          resumeAllowed = true
          player.togglePlayback()
        }
        let t = position < first.buffer.duration - 1 ? max(0, position) : 0
        send(.seek(t))
        send(.play(true))
        if !automatic {
          note = "手动混音"
        } else if sides[1] != nil {
          arm(out: 0, time: t, rate: 1)
        } else {
          note = "仅 A 轨可用，可从队列装入 B 轨"
        }
        active = true
        trace("双轨输出已启动")
        loadingSide = nil
        prepareTask = nil
        observe()
        preview()
        if source == .smart, !requestedRecommendation, let id = recommendationID(for: current) {
          refreshSmart(id)
        }
      } catch {
        guard !Task.isCancelled else { return }
        output?.stop()
        output = nil
        failure = loadMessage(error) + " · 普通播放已保留。"
        trace("准备失败 · " + status)
        #if DEBUG && targetEnvironment(simulator)
          if MeloXDesignPreview.usesDJSignals {
            let e = error as NSError
            failure = "\(status) · \(e.domain) \(e.code) · \(failure ?? "")"
            print("[DJ fixture] " + (failure ?? ""))
          }
        #endif
        prepareTask = nil
      }
    }
  }

  func stop() {
    trace("退出或取消")
    stopPreview()
    requestID = UUID()
    prepareTask?.cancel()
    prepareTask = nil
    queueTask?.cancel()
    queueTask = nil
    polling?.cancel()
    polling = nil
    output?.stop()
    output = nil
    active = false
    if resumeAllowed, let id = resumeID, player.currentSong?.id == id,
      !player.isPlaying, !player.isLoading, !player.isListenTogetherSessionActive,
      player.seekRevision == originalSeek
    {
      player.togglePlayback()
    }
    resumeID = nil
    resumeAllowed = false
  }

  private func observe() {
    polling = Task { [weak self] in
      while !Task.isCancelled {
        self?.tick()
        try? await Task.sleep(for: .milliseconds(33))
      }
    }
  }

  func tick() {
    guard let m = mixer, active else { return }
    if player.isPlaying || player.currentSong?.id != originalID
      || player.isListenTogetherSessionActive || player.seekRevision != originalSeek
    {
      resumeAllowed = false
      stop()
      failure = "普通播放器已接管音频。"
      return
    }
    // A sample-rate/route renegotiation can stop AVAudioEngine without an
    // interruption-began notification. Require an explicit resume in that case.
    if !interrupted, output?.running == false { interrupt() }
    for (side, time) in pendingReleases where m.set(.scratch(false, time), on: side) {
      pendingReleases[side] = nil
    }
    let state = m.snapshot
    if meters != state { meters = state }
    if automatic && cross != state.cross { cross = state.cross }
    if let pending = retirement, state[pending.side].retireRequests == pending.acknowledgement {
      retirement = nil
      if !state[pending.side].loaded {
        // Never record an unplayed recommendation as listening history.
        sides[pending.side] = nil
        rebuild()
        enqueueNext()
      }
    }
    if retryRetirement { reconcileStandby() }
    guard handoffs != state.handoffs else { return }
    handoffs = state.handoffs
    trace("完成交接 " + String(handoffs))
    let old = lead
    lead = 1 - old
    if let a = sides[old]?.song.id, let b = sides[lead]?.song.id {
      seen.insert(a)
      catalog.log(a, b)
      persist()
    }
    guard automatic else { return }
    note = "已接入下一首"
    rebuild()
    if source == .smart, queue.count < 4, let current = recommendationID(for: sides[lead]?.song) {
      refreshSmart(current)
    }
    enqueueNext()
  }

  private func enqueueNext() {
    guard active, automatic, loadingSide == nil, prepareTask == nil,
      retirement == nil, !retryRetirement
    else { return }
    if let loaded = sides[1 - lead], !seen.contains(loaded.song.id) { return }
    guard !queue.isEmpty else {
      note = "当前为最后一首"
      return
    }
    let free = 1 - lead
    stopPreview()
    loadingSide = free
    prepareTask = Task { [weak self] in
      guard let self else { return }
      do {
        try await fill(side: free)
        try Task.checkCancellation()
        if !automatic { return }
        if let state = mixer?.snapshot, let track = sides[free], !skipped.contains(track.song.id),
          !seen.contains(track.song.id)
        {
          arm(out: lead, time: state[lead].time, rate: state[lead].rate)
        } else {
          note = "未找到可接入的完整音源"
        }
      } catch { if Task.isCancelled { return } }
      loadingSide = nil
      prepareTask = nil
      preview()
    }
  }

  private func fill(side: Int) async throws {
    // Do not stream an entire library on failures. Further candidates remain selectable.
    for candidate in queue.prefix(4) {
      try Task.checkCancellation()
      do {
        let prepared = try await load(candidate, side: side)
        try Task.checkCancellation()
        try install(prepared, song: candidate, side: side)
        return
      } catch {
        try Task.checkCancellation()
        if error is DJDeadline {
          queueNote = status + "超时，可重试"
          return
        }
        skipped.insert(candidate.id)
        queueNote = "已跳过不可用音源 · \(candidate.name)"
        rebuild()
      }
    }
  }

  private func loadMessage(_ error: Error) -> String {
    if let timeout = error as? DJDeadline {
      return timeout.stage == nil ? status + "超时，请重试。" : timeout.localizedDescription
    }
    if let failure = error as? DJError { return failure.localizedDescription }
    if let network = error as? URLError, network.code == .timedOut {
      return "音源连接超时，请重试。"
    }
    return "音源读取或音频解码失败，请重试。"
  }

  private func load(_ song: Song, side: Int) async throws -> DJPrepared {
    try Task.checkCancellation()
    guard !song.isPodcastProgram else { throw DJError.unavailable }
    let prefix = side == 0 ? "A" : "B"
    status = "\(prefix) · 正在确认播放权限"
    let id = UUID()
    requestID = id
    defer { if requestID == id { requestID = UUID() } }
    do {
      let source = try await DJWork.limit(.seconds(30), stage: "确认播放权限") { [weak self] in
        guard let self else { throw CancellationError() }
        return try await self.resolve(song)
      }
      try Task.checkCancellation()
      let update: @MainActor @Sendable (String) -> Void = { [weak self] text in
        guard let self, self.requestID == id, !Task.isCancelled else { return }
        self.status = "\(prefix) · \(text)"
      }
      let record = catalog[song.id]
      // Individual network, decode and analysis limits apply inside DJLoader.
      // Keep a separate overall safety ceiling, not a shared 120s transfer/PCM deadline.
      let budget: Duration = source.url.isFileURL ? .seconds(140) : .seconds(260)
      let prepared = try await DJWork.limit(budget) { [loader] in
        try await loader.load(song, source: source, cached: record, progress: update)
      }
      try Task.checkCancellation()
      #if DEBUG && targetEnvironment(simulator)
        let head = prepared.record.start?.evidence.rawValue ?? "none"
        let tail = prepared.record.end?.evidence.rawValue ?? "none"
        trace(prefix + " · 准备完成 · head=" + head + " tail=" + tail)
      #endif
      return prepared
    } catch let deadline as DJDeadline {
      if requestID == id {
        loader = DJLoader()
        trace("超时 · " + status)
      }
      throw deadline
    }
  }

  private func resolve(_ song: Song) async throws -> PlaybackSource {
    #if DEBUG && targetEnvironment(simulator)
      if MeloXDesignPreview.isEnabled {
        guard let source = MeloXDesignPreview.djSource(for: song.id) else {
          throw DJError.unavailable
        }
        return source
      }
    #endif
    if let ref = song.musicSource { return try await MusicSourceLibrary.shared.resolve(ref) }
    if LocalMusicLibrary.identifiers.contains(song.id) {
      return try await LocalMusicLibrary.shared.source(for: song.id)
    }
    if let local = downloads.localPlaybackSource(songID: song.id) { return local }
    return try await api.djPlaybackSource(for: song)
  }

  private func install(_ prepared: DJPrepared, song: Song, side: Int) throws {
    guard mixer?.mount(side, prepared.buffer) == true else { throw DJError.busy }
    if let old = sides[side] { seen.insert(old.song.id) }
    sides[side] = DJSide(
      song: song, waveform: prepared.waveform, duration: prepared.buffer.duration,
      record: prepared.record)
    catalog.save(prepared.record)
    persist()
    rebuild()
  }

  func canLoadManual(_ side: Int) -> Bool {
    let observed = meters
    guard (0..<2).contains(side), active, !interrupted, retirement == nil, loadingSide == nil,
      touches[side] == nil, let state = mixer?.snapshot ?? observed
    else { return false }
    return !state[side].playing && !state[side].scratching
  }

  func loadManual(_ song: Song, side: Int) {
    // Use the live renderer state. Switching modes must not silently cancel a load
    // or interrupt an audible deck just because its old UI snapshot was stale.
    guard canLoadManual(side) else {
      note = loadingSide != nil ? "正在装载，请稍候或取消" : "请先暂停要更换的轨道"
      return
    }
    if automatic { mode(false) }
    stopPreview()
    loadingSide = side
    prepareTask = Task { [weak self] in
      guard let self else { return }
      do {
        let data = try await load(song, side: side)
        try Task.checkCancellation()
        guard active, !automatic, !interrupted, loadingSide == side, touches[side] == nil,
          let state = mixer?.snapshot, !state[side].playing, !state[side].scratching else {
          throw DJError.busy
        }
        try install(data, song: song, side: side)
        note = "已装载 · \(song.name)"
      } catch {
        guard !Task.isCancelled else { return }
        note = "未能装载 · " + loadMessage(error) + " 原轨道已保留。"
      }
      loadingSide = nil
      prepareTask = nil
      preview()
    }
  }

  func loadNext() {
    if canLoadNext { enqueueNext() }
  }
  func cancelLoad() {
    requestID = UUID()
    if loadingSide != nil { note = "已取消装载" }
    prepareTask?.cancel()
    prepareTask = nil
    loadingSide = nil
  }

  private func persist() {
    if let data = try? JSONEncoder().encode(catalog) { defaults.set(data, forKey: storageKey) }
  }
  func cached(_ id: Int) -> DJRecord? { catalog[id] }

  private func stopPreview() {
    previewID = UUID()
    previewTask?.cancel()
    previewTask = nil
    analyzingID = nil
  }

  // Fixed horizon, not a scanner. Never keep a remote download or use a
  // previous authorization when the deck actually mounts. One worker at a time.
  private func preview() {
    guard active, loadingSide == nil, retirement == nil, previewTask == nil else { return }
    let candidates = queue.prefix(2).filter {
      catalog[$0.id]?.reusable != true && !previewFailures.contains($0.id)
    }
    guard !candidates.isEmpty else { return }
    let generation = UUID()
    previewID = generation
    previewTask = Task(priority: .utility) { [weak self] in
      guard let self else { return }
      defer {
        if previewID == generation {
          analyzingID = nil
          previewTask = nil
        }
      }
      let worker = DJLoader()
      for candidate in candidates {
        guard !Task.isCancelled, previewID == generation, active,
          queue.contains(where: { $0.id == candidate.id })
        else { return }
        analyzingID = candidate.id
        let cached = catalog[candidate.id]
        do {
          let item = try await DJWork.limit(.seconds(90)) { [weak self] in
            guard let self else { throw CancellationError() }
            let source = try await self.resolve(candidate)
            try Task.checkCancellation()
            return try await worker.load(
              candidate, source: source, cached: cached, progress: { _ in }
            ).record
          }
          try Task.checkCancellation()
          guard previewID == generation, queue.contains(where: { $0.id == candidate.id }) else {
            return
          }
          catalog.save(item)
          persist()
          rebuild()
        } catch {
          guard !Task.isCancelled, previewID == generation else { return }
          previewFailures.insert(candidate.id)
        }
      }
    }
  }
  private func rebuild() {
    let pool = source == .smart ? smart : favorites ?? []
    var byID = [Int: Song]()
    var ids = [Int]()
    for song in pool where !song.isPodcastProgram && byID[song.id] == nil {
      byID[song.id] = song
      ids.append(song.id)
    }
    let excluded = seen.union(skipped).union(sides.compactMap { $0?.song.id })
    let standby = retirement == nil ? sides[1 - lead]?.song.id : nil
    let after = standby.flatMap { seen.contains($0) ? nil : $0 } ?? sides[lead]?.song.id ?? 0
    queue = catalog.ranked(
      ids, after: after,
      excluding: excluded
    ).compactMap { byID[$0] }
  }

  private func appendRecommendations(_ songs: [Song]) {
    var ids = Set(smart.map(\.id))
    for song in songs where !song.isPodcastProgram && ids.insert(song.id).inserted {
      smart.append(song)
    }
  }

  // Source changes affect the next *unplayed* deck. The transport may already
  // be blending while this UI snapshot still shows a waiting deck. Only the
  // renderer can release it, and the replacement waits for acknowledgement.
  private func reconcileStandby(returningToAuto: Bool = false) {
    retryRetirement = false
    guard active, automatic, retirement == nil, let mixer else { return }
    let state = mixer.snapshot
    let free = 1 - lead
    guard state.handoffs == handoffs else { return }
    guard let next = sides[free], !seen.contains(next.song.id) else {
      enqueueNext()
      return
    }
    if !returningToAuto && (state.blending || state[free].playing) {
      note = "本次交接完成后使用新队列"
      return
    }
    let eligible: Bool
    switch source {
    case .smart:
      eligible = smart.contains { $0.id == next.song.id }
    case .favorites:
      // The library has the full ID set before paged details finish loading.
      eligible =
        canRecommend
        && (favorites?.contains { $0.id == next.song.id }
          ?? library.contains(song: next.song))
    }
    if eligible {
      if returningToAuto { arm(out: lead, time: state[lead].time, rate: state[lead].rate) }
      return
    }
    guard mixer.set(.retireIdle(expectedHandoffs: handoffs), on: free) else {
      retryRetirement = true
      note = "正在等待音频队列"
      return
    }
    retirement = (free, state[free].retireRequests &+ 1)
    note = "正在更换待播轨道"
  }

  private func refreshSmart(_ id: Int) {
    queueTask?.cancel()
    queueNote = "正在匹配相似歌曲"
    queueTask = Task { [weak self] in
      guard let self else { return }
      do {
        let extra = try await DJWork.limit(.seconds(12)) { [api] in
          try await api.similarSongs(id: id)
        }
        try Task.checkCancellation()
        appendRecommendations(extra)
        queueNote = ""
        rebuild()
        if automatic && mixer?.snapshot.armed == false && !queue.isEmpty { enqueueNext() }
        preview()
      } catch { if !Task.isCancelled { queueNote = "推荐暂不可用，保留原播放队列" } }
    }
  }

  func select(_ next: Source) {
    stopPreview()
    previewFailures.removeAll()
    queueTask?.cancel()
    if automatic && loadingSide != nil { cancelLoad() }
    source = next
    favorites = nil
    queueNote = ""
    rebuild()
    reconcileStandby()
    if next == .smart {
      preview()
      if let id = recommendationID(for: sides[dominant]?.song) { refreshSmart(id) }
      return
    }
    guard canRecommend else {
      queueNote = "请先登录以载入我的喜欢"
      return
    }
    queueNote = "正在读取全部收藏"
    queueTask = Task { [weak self] in
      guard let self else { return }
      do {
        let songs = try await DJWork.limit(.seconds(45)) { [library] in
          try await library.favoriteSongsForPlayback()
        }
        try Task.checkCancellation()
        guard library.isLoggedIn else {
          queueNote = "请先登录以载入我的喜欢"
          reconcileStandby()
          return
        }
        var ids = Set<Int>()
        favorites = songs.filter { !$0.isPodcastProgram && ids.insert($0.id).inserted }
        queueNote = "已读取 \(ids.count) 首收藏" + (automatic ? "" : " · 手动模式保留双轨")
        rebuild()
        reconcileStandby()
        preview()
      } catch { if !Task.isCancelled { queueNote = "收藏读取失败，请重试" } }
    }
  }

  @discardableResult private func send(_ action: DJMixer.Action, _ side: Int = 0) -> Bool {
    guard mixer?.set(action, on: side) == true else {
      note = "音频设备忙，请重试"
      return false
    }
    return true
  }
  private func arm(out: Int, time: Double, rate: Double) {
    guard let a = sides[out], let b = sides[1 - out] else { return }
    let plan = DJTransition(
      out: a.record.end, rate: rate, time: time, duration: a.duration,
      incoming: b.record.start, nextDuration: b.duration)
    guard send(.schedule(plan), out) else { return }
    if plan.matched {
      note = "首拍同步 · \(Int(plan.overlap.rounded())) 秒交接"
    } else {
      let reason: String
      if a.record.end?.reliable != true {
        reason = (out == 0 ? "A" : "B") + " 尾段" + Self.reason(a.record.end)
      } else if b.record.start?.reliable != true {
        reason = (out == 0 ? "B" : "A") + " 开头" + Self.reason(b.record.start)
      } else if let x = a.record.end, let y = b.record.start,
        DJMatch(reference: x, rate: rate, incoming: y) == nil
      {
        reason = "倍半速匹配仍超出 ±8%"
      } else {
        reason = "可交接小节不足"
      }
      note = reason + " · 曲终顺播"
    }
  }

  func mode(_ auto: Bool) {
    guard auto != automatic else { return }
    releasePlatters()
    cancelLoad()
    send(.cancel)
    automatic = auto
    if !auto {
      note = "手动混音"
      cross = meters?.cross ?? cross
      return
    }
    tutorial = nil
    lead = dominant
    if sides[lead] == nil { lead = 1 - lead }
    for s in 0...1 {
      send(.loop(0, 0), s)
      sides[s]?.loopBeats = 0
      setStrip(DJStrip(), side: s)
    }
    send(.play(false), 1 - lead)
    send(.cross(Float(lead)))
    send(.play(true), lead)
    rebuild()
    reconcileStandby(returningToAuto: true)
  }
  func pause() {
    if paused && interrupted {
      do {
        try output?.start(volume: player.volume)
        interrupted = false
      } catch {
        note = "设备尚未恢复"
        return
      }
    }
    releasePlatters()
    if send(.pause(!paused)) { paused.toggle() }
  }
  func interrupt() {
    guard active else {
      if prepareTask != nil {
        stop()
        failure = "音频设备已变更，请确认后重新进入。"
      }
      return
    }
    releasePlatters()
    resumeAllowed = false
    interrupted = true
    paused = true
    send(.pause(true))
    output?.suspend()
    note = "输出已中断 · 请确认设备后继续"
  }
  func toggle(_ s: Int) {
    guard (0..<2).contains(s), !automatic, !paused, sides[s] != nil, retirement?.side != s,
      loadingSide != s else { return }
    if send(.play(!(mixer?.snapshot[s].playing ?? false)), s) { advance(0) }
  }
  func seek(_ t: Double, _ s: Int) {
    guard let side = sides[s] else { return }
    mode(false)
    sides[s]?.loopBeats = 0
    send(.seek(min(side.duration, max(0, t))), s)
  }
  func scratch(_ touching: Bool, target: Double, side s: Int) {
    if touching {
      guard !automatic, !paused, sides[s] != nil else { return }
      pendingReleases[s] = nil
      touches[s] = target
    } else if touches.removeValue(forKey: s) == nil {
      return
    }
    sides[s]?.loopBeats = 0
    if send(.scratch(touching, target), s) {
      if !touching { advance(1) }
    } else if !touching {
      pendingReleases[s] = target
    }
  }
  func releasePlatters() {
    for (side, time) in touches where !send(.scratch(false, time), side) {
      pendingReleases[side] = time
    }
    touches.removeAll()
  }
  func speed(_ rate: Double, side: Int) {
    mode(false)
    send(.speed(rate), side)
  }
  func setStrip(_ value: DJStrip, side: Int) {
    if send(.mix(value), side) { strips[side] = value }
  }
  func setCross(_ value: Float) {
    guard !automatic else { return }
    guard cross != value, send(.cross(value)) else { return }
    cross = value
    advance(3)
  }
  func grid(_ s: Int) -> DJGrid? { sides[s]?.grid(at: meters?[s].time ?? 0) }
  func tempo(_ s: Int) -> DJGrid? { sides[s]?.tempo(at: meters?[s].time ?? 0) }
  static func reason(_ g: DJGrid?) -> String {
    guard let g else { return "未检出稳定周期" }
    if g.evidence == .manual { return "手动校正" }
    if g.evidence == .periodicity { return "仅测得周期" }
    if !g.hasDownbeat { return "首拍未确认" }
    return g.reliable ? "可对拍" : "拟合度不足"
  }
  func confidence(_ s: Int) -> String {
    guard sides[s] != nil else { return "未装载" }
    guard let g = grid(s) else { return tempo(s) == nil ? "周期不稳" : "本段待校正" }
    if g.evidence == .manual { return "手动校正" }
    return Self.reason(g) + " " + String(Int((g.confidence * 100).rounded())) + "%"
  }
  func sync(_ s: Int) {
    guard let ref = grid(1 - s), let incoming = grid(s), let state = meters,
      let match = DJMatch(reference: ref, rate: state[1 - s].rate, incoming: incoming)
    else {
      note = "请校正两轨首拍，速度差须在 ±8% 内"
      return
    }
    mode(false)
    sides[s]?.loopBeats = 0
    guard send(.align(ref, incoming, match), s) else { return }
    note = match.multiple == 1 ? "已同步小节相位" : "已按倍半速同步节拍"
  }
  func loop(_ beats: Int, side s: Int) {
    guard let side = sides[s], let pos = meters?[s].time else { return }
    guard [4, 8, 16].contains(beats) else { return }
    if side.loopBeats == beats {
      if send(.loop(0, 0), s) { sides[s]?.loopBeats = 0 }
      return
    }
    guard let grid = grid(s), grid.confidence >= 0.72 else {
      note = "请先校正节拍"
      return
    }
    let start = max(0, grid.anchor + floor((pos - grid.anchor) / grid.period) * grid.period)
    let end = start + Double(beats) * grid.period
    guard end <= side.duration else {
      note = "余下长度不足"
      return
    }
    mode(false)
    if send(.loop(start, end), s) { sides[s]?.loopBeats = beats }
  }
  func cue(_ s: Int, pad: Int? = nil, replace: Bool = false) {
    guard var record = sides[s]?.record, let position = meters?[s].time else { return }
    let existing: Double?
    if let pad {
      guard (0..<8).contains(pad) else { return }
      existing = record.pads[pad]
    } else {
      existing = record.cue
    }
    if !replace, let existing {
      seek(existing, s)
      if pad != nil { advance(2) }
      return
    }
    if let pad {
      record.pads[pad] = replace ? nil : position
      if !replace { advance(2) }
    } else {
      record.cue = position
    }
    update(record, s)
  }
  func correct(_ s: Int, bpm: Double?, anchor: Double) {
    guard var record = sides[s]?.record else { return }
    if let bpm {
      guard let grid = DJGrid(bpm: bpm, anchor: anchor), anchor < (sides[s]?.duration ?? 0) else {
        return
      }
      record.manual = grid
    } else {
      record.manual = nil
    }
    mode(false)
    send(.loop(0, 0), s)
    sides[s]?.loopBeats = 0
    update(record, s)
  }
  private func update(_ record: DJRecord, _ s: Int) {
    sides[s]?.record = record
    catalog.save(record)
    persist()
  }
  func advance(_ index: Int) {
    if tutorial == index { tutorial = index == 3 ? nil : index + 1 }
  }
}
