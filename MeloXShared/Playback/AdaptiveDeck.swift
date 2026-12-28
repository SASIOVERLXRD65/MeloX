import AVFoundation
import AudioStreaming
import SwiftUI

@MainActor @Observable
final class AdaptiveDeck {
  private(set) var songID: Int?
  private(set) var features: AudioFeatures?
  private(set) var status = "等待播放"
  private(set) var genre: String?
  private(set) var beatBPM: Double?
  private(set) var moodStatus = "等待音频 · 仅在本机分析"
  private var emotion: EmotionInput?
  @ObservationIgnored private var moodTask: Task<Void, Never>?
  private var source: URL?
  private var cacheID = ""
  private var task: Task<Void, Never>?
  var supported: Bool { graph?.supported ?? false }
  private weak var graph: DSPProcessingGraph?

  deinit {
    moodTask?.cancel()
  }

  func reset() {
    stopMood()
    task?.cancel()
    task = nil
    graph = nil
    songID = nil
    features = nil
    genre = nil
    beatBPM = nil
    source = nil
    status = "等待播放"
  }

  func bind(_ graph: DSPProcessingGraph, id: Int?, source: PlaybackSource, rate: Double) {
    reset()
    self.graph = graph
    self.source = source.url
    songID = id
    cacheID =
      "\(id ?? 0):\(source.bitrate ?? 0):\(source.format ?? ""):\(rate):\(source.url.isFileURL)"
    status = graph.supported ? "等待采集 8 秒音频" : "当前格式直通"
  }

  func useBeat(_ bpm: Double) {
    guard bpm.isFinite, bpm > 0 else { return }
    beatBPM = bpm
  }

  private func stopMood() {
    moodTask?.cancel()
    moodTask = nil
    emotion = nil
    moodStatus = "等待音频 · 仅在本机分析"
  }

  private func startMoodIfNeeded() {
    guard moodTask == nil, let graph, graph.supported else { return }
    let key = songID == nil ? nil : cacheID
    moodStatus = "正在本机分析音乐情绪…"
    moodTask = Task(priority: .utility) { [weak self] in
      do {
        let result = try await AudioAnalysisCache.shared.mood.analyze(graph, songKey: key)
        guard !Task.isCancelled, let self, self.graph === graph else { return }
        self.emotion = result
        self.moodStatus = result?.label.map { "音乐情绪倾向 · " + $0 } ?? "情绪不明确，沿用智能音效"
        AudioEffectStateManager.shared.refresh()
      } catch {
        guard !Task.isCancelled, let self, self.graph === graph else { return }
        self.moodStatus = "情绪分析暂不可用，沿用智能音效"
      }
    }
  }

  func parameters(active: Bool, warmth: Double) -> SoundParameters? {
    let state = AudioEffectStateManager.shared
    if active && features != nil && state.moodAvailable && state.moodEnabled {
      startMoodIfNeeded()
    } else if moodTask != nil {
      stopMood()
    }
    guard active else {
      task?.cancel()
      task = nil
      return nil
    }
    if let features {
      return IntelligentSoundEngine.decide(
        features, beatBPM: beatBPM, genre: genre, warmth: warmth, emotion: emotion)
    }
    guard task == nil, let graph, graph.supported, let url = source else { return nil }
    let key = cacheID
    let canCache = songID != nil
    task = Task { [weak self] in
      let cache = AudioAnalysisCache.shared
      let (cached, token) = await cache.read(key)
      var result = canCache ? cached : nil
      if result == nil {
        while !graph.ready {
          do { try await Task.sleep(for: .seconds(2)) } catch { return }
          guard self != nil else { return }
        }
        let work = Task.detached(priority: .utility) { graph.analyze() }
        result = await withTaskCancellationHandler {
          await work.value
        } onCancel: {
          work.cancel()
        }
        guard !Task.isCancelled else { return }
        if let result, canCache { await cache.insert(result, id: key, token: token) }
      }
      var tag: String?
      if url.isFileURL, !Task.isCancelled,
        let items = try? await AVURLAsset(url: url).load(.metadata)
      {
        for item in items where item.identifier?.rawValue.lowercased().contains("genre") == true {
          if let value = try? await item.load(.stringValue) {
            tag = value
            break
          }
        }
      }
      guard !Task.isCancelled, let self, self.graph === graph else { return }
      self.genre = tag
      self.features = result
      self.status = result == nil ? "未检测到有效信号，保持原声" : "已完成本地分析"
      AudioEffectStateManager.shared.refresh()
    }
    return nil
  }
}
