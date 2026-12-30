@preconcurrency import AVFoundation
import AudioStreaming
import CryptoKit
import Foundation

nonisolated enum DJError: LocalizedError {
  case unavailable, length, incomplete, busy, audio, changed
  var errorDescription: String? {
    switch self {
    case .unavailable: "没有可用的完整音源，或当前格式不支持 DJ。"
    case .length: "仅支持 3 秒至 10 分钟的音轨，网络文件上限 128 MB。"
    case .incomplete: "音轨不完整，无法装载。"
    case .busy: "音频控制队列繁忙，请重试。"
    case .audio: "无法启动双轨输出，请检查音频设备。"
    case .changed: "普通播放已切歌或正在过渡，请重新进入。"
    }
  }
}

nonisolated private final class DJDownloadLimit: NSObject, URLSessionDownloadDelegate {
  func urlSession(
    _ session: URLSession, task: URLSessionTask,
    willPerformHTTPRedirection response: HTTPURLResponse,
    newRequest request: URLRequest, completionHandler: @escaping @Sendable (URLRequest?) -> Void
  ) {
    guard let destination = request.url, destination.scheme?.lowercased() == "https" else {
      completionHandler(nil)
      return
    }
    // Never carry a custom source's credentials across an origin change.
    if destination.host?.lowercased() != response.url?.host?.lowercased()
      || destination.port != response.url?.port
    {
      completionHandler(URLRequest(url: destination, timeoutInterval: 45))
    } else {
      completionHandler(request)
    }
  }
  func urlSession(
    _ session: URLSession, downloadTask: URLSessionDownloadTask,
    didFinishDownloadingTo location: URL
  ) {}
  func urlSession(
    _ session: URLSession, downloadTask: URLSessionDownloadTask,
    didWriteData bytesWritten: Int64, totalBytesWritten: Int64,
    totalBytesExpectedToWrite: Int64
  ) {
    if max(totalBytesWritten, totalBytesExpectedToWrite) > 134_217_728 { downloadTask.cancel() }
  }
}

// Single-owner handoff from the media queue. The decoder no longer writes
// to the buffer by the time it crosses into the analysis actor.
nonisolated private struct DJDecoded: @unchecked Sendable {
  let buffer: DJBuffer
  let signature: String
  let directWave: Bool
}

nonisolated private final class DJAssetInput: @unchecked Sendable {
  let asset: AVURLAsset
  let track: AVAssetTrack
  init(asset: AVURLAsset, track: AVAssetTrack) {
    self.asset = asset
    self.track = track
  }
}

actor DJLoader {
  private var analyzer: AutoMixAudioAnalyzer?

  func load(
    _ song: Song, source: PlaybackSource, cached: DJRecord?,
    progress: @escaping @MainActor @Sendable (String) -> Void
  ) async throws -> DJPrepared {
    var staging: URL?
    defer {
      if let staging { try? FileManager.default.removeItem(at: staging) }
      withExtendedLifetime(source.folderAccess) {}
    }
    var url = source.url
    if !url.isFileURL {
      guard url.scheme?.lowercased() == "https" else { throw DJError.unavailable }
      await progress("正在准备完整音源")
      var request = URLRequest(url: url, timeoutInterval: 45)
      for (key, value) in source.headers { request.setValue(value, forHTTPHeaderField: key) }
      let session = URLSession(configuration: .ephemeral)
      defer { session.invalidateAndCancel() }
      let (file, response) = try await session.download(for: request, delegate: DJDownloadLimit())
      defer { try? FileManager.default.removeItem(at: file) }
      guard (try file.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? Int.max) <= 134_217_728
      else { throw DJError.length }
      guard let http = response as? HTTPURLResponse, http.statusCode == 200,
        http.url?.scheme?.lowercased() == "https"
      else { throw DJError.unavailable }
      let ext = url.pathExtension.isEmpty ? (source.format ?? "audio") : url.pathExtension
      let safe = String(ext.filter { $0.isLetter || $0.isNumber }.prefix(10))
      url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        .appendingPathExtension(safe)
      try FileManager.default.moveItem(at: file, to: url)
      staging = url
    }
    try Task.checkCancellation()
    // Only a resolved local file qualifies for reuse. Do not retain a remote download.
    await progress("正在检查本地缓存")
    let identity = staging == nil ? DJFileStamp(url: url, id: song.id) : nil
    if let identity, let cached, let hit = await DJLocalCache.shared.get(identity, record: cached) {
      await progress("已载入本地缓存")
      return hit
    }
    let localURL = url
    let decoded: DJDecoded
    await progress("正在检查音频格式与 PCM 数据")
    let direct = try await DJWork.read { token -> DJDecoded? in
      defer { withExtendedLifetime(source.folderAccess) {} }
      var hash = SHA256()
      do {
        guard
          let buffer = try DJWaveFile.read(
            localURL, check: token.check,
            consume: { data, _, _ in
              hash.update(data: data)
            })
        else { return nil }
        return DJDecoded(buffer: buffer, signature: Self.digest(hash), directWave: true)
      } catch DJWaveFile.ReadError.duration { throw DJError.length } catch is DJWaveFile.ReadError {
        throw DJError.incomplete
      }
    }
    try Task.checkCancellation()
    if let direct {
      decoded = direct
      await progress("已读取 WAV · \(direct.buffer.frames) 帧")
    } else {
      await progress("正在打开音轨")
      let asset = AVURLAsset(url: url)
      guard let track = try await asset.loadTracks(withMediaType: .audio).first else {
        throw DJError.unavailable
      }
      try Task.checkCancellation()
      await progress("正在确认时长")
      let length = try await asset.load(.duration).seconds
      guard (3...600).contains(length) else { throw DJError.length }
      let input = DJAssetInput(asset: asset, track: track)
      await progress("正在解码音频")
      decoded = try await DJWork.read { token in
        defer { withExtendedLifetime(source.folderAccess) {} }
        return try Self.decode(input, duration: length, token: token)
      }
      guard abs(decoded.buffer.duration - length) < 1.5 else { throw DJError.incomplete }
      await progress("已解码 · \(decoded.buffer.frames) 帧")
    }
    let buffer = decoded.buffer
    let signature = decoded.signature
    try Task.checkCancellation()
    let duration = buffer.duration
    guard (3...600).contains(duration),
      song.durationMS <= 0 || duration >= Double(song.durationMS) / 1000 - 3
    else { throw DJError.incomplete }
    await progress("正在生成双轨波形")
    let wave = buffer.waveform()
    guard !wave.isEmpty else { throw DJError.incomplete }
    try Task.checkCancellation()
    await progress("正在校验分析缓存")
    if let identity, identity == DJFileStamp(url: url, id: song.id),
      let frozen = buffer.sharedCopy()
    {
      await DJLocalCache.shared.put(
        identity, buffer: frozen, waveform: wave, fingerprint: signature)
    }
    try Task.checkCancellation()
    if let cached, cached.fingerprint == signature {
      return DJPrepared(buffer: buffer, waveform: wave, record: cached)
    }
    if analyzer == nil { analyzer = AutoMixAudioAnalyzer() }
    await progress("正在分析开头节拍")
    let start = try await measure(buffer, wave: wave, tail: false)
    var end = start
    if duration > 32 {
      await progress("正在分析结尾节拍")
      end = try await measure(buffer, wave: wave, tail: true)
    }
    await progress("正在整理节拍与音轨信息")
    var key: String?
    var genre: String?
    if !decoded.directWave, let metadata = try? await AVURLAsset(url: url).load(.metadata) {
      for value in metadata {
        let name = value.identifier?.rawValue.lowercased() ?? ""
        if name.hasSuffix("tkey") || name.hasSuffix("initialkey") {
          key = try? await value.load(.stringValue)
        }
        if name.hasSuffix("tcon") || name.hasSuffix("genre") || name.hasSuffix("©gen") {
          genre = try? await value.load(.stringValue)
        }
      }
    }
    try Task.checkCancellation()
    let record = DJRecord(
      id: song.id, fingerprint: signature, head: start, tail: end, key: key, genre: genre)
    return DJPrepared(buffer: buffer, waveform: wave, record: record)
  }

  private func measure(_ buffer: DJBuffer, wave: [Float], tail: Bool) async throws -> DJGrid? {
    var model: DJGrid.Model?
    let samples = buffer.beatWindow(tail: tail)
    let offset = tail ? max(0, buffer.duration - 32) : 0
    try Task.checkCancellation()
    if let analyzer, !samples.isEmpty,
      let a = try? await DJWork.limit(
        .seconds(10),
        {
          try await analyzer.djWindow(samples: samples, regionStart: offset)
        }), a.finalAllZeroSegmentCount == 0
    {
      let down = a.downbeats.filter { a.downbeatActivation(at: $0) >= 0.15 }
      model = DJGrid.Model(bpm: a.bpm, confidence: a.confidence, beats: a.beats, downbeats: down)
    }
    try Task.checkCancellation()
    let grid = DJGrid.measure(wave, tail: tail, model: model)
    try Task.checkCancellation()
    return grid
  }

  private nonisolated static func digest(_ hash: SHA256) -> String {
    hash.finalize().map { String(format: "%02x", $0) }.joined()
  }

  private nonisolated static func decode(
    _ input: DJAssetInput, duration: Double, token: DJReadCancellation
  ) throws -> DJDecoded {
    let reader = try AVAssetReader(asset: input.asset)
    try token.onCancel { reader.cancelReading() }
    let output = AVAssetReaderTrackOutput(
      track: input.track,
      outputSettings: [
        AVFormatIDKey: kAudioFormatLinearPCM, AVSampleRateKey: 44100.0, AVNumberOfChannelsKey: 2,
        AVLinearPCMBitDepthKey: 16, AVLinearPCMIsFloatKey: false,
        AVLinearPCMIsBigEndianKey: false, AVLinearPCMIsNonInterleaved: false,
      ])
    guard reader.canAdd(output),
      let pcm = DJBuffer(reserving: Int(min(duration + 1.5, 600) * 44100))
    else { throw DJError.audio }
    output.alwaysCopiesSampleData = false
    reader.add(output)
    try token.check()
    guard reader.startReading() else { throw DJError.unavailable }
    defer { if reader.status == .reading { reader.cancelReading() } }
    var hash = SHA256()
    while reader.status == .reading {
      try token.check()
      guard let sample = output.copyNextSampleBuffer() else { break }
      try token.check()
      guard let description = CMSampleBufferGetFormatDescription(sample),
        let format = CMAudioFormatDescriptionGetStreamBasicDescription(description)?.pointee,
        format.mSampleRate == 44100, format.mChannelsPerFrame == 2,
        format.mBytesPerFrame == 4, format.mBitsPerChannel == 16,
        format.mFormatFlags & kAudioFormatFlagIsSignedInteger != 0,
        let block = CMSampleBufferGetDataBuffer(sample)
      else { throw DJError.incomplete }
      let bytes = CMBlockBufferGetDataLength(block)
      guard bytes > 0 && bytes % 4 == 0 && bytes <= 4 * 44100 * 10 else { throw DJError.incomplete }
      guard pcm.frames + bytes / 4 <= Int(min(duration + 1.5, 600) * 44100) else {
        throw DJError.incomplete
      }
      var interleaved = [Int16](repeating: 0, count: bytes / 2)
      try interleaved.withUnsafeMutableBytes { data in
        guard let address = data.baseAddress,
          CMBlockBufferCopyDataBytes(block, atOffset: 0, dataLength: bytes, destination: address)
            == kCMBlockBufferNoErr
        else { throw DJError.incomplete }
        hash.update(bufferPointer: UnsafeRawBufferPointer(data))
        guard pcm.append(UnsafeBufferPointer(data.bindMemory(to: Int16.self))) else {
          throw DJError.length
        }
      }
    }
    guard reader.status == .completed else { throw DJError.incomplete }
    return DJDecoded(buffer: pcm, signature: digest(hash), directWave: false)
  }
}
