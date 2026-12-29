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

actor DJLoader {
  private let analyzer = AutoMixAudioAnalyzer()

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
    let identity = staging == nil ? DJFileStamp(url: url, id: song.id) : nil
    if let identity, let cached, let hit = await DJLocalCache.shared.get(identity, record: cached) {
      return hit
    }
    await progress("正在读取波形")
    let asset = AVURLAsset(url: url)
    guard let track = try await asset.loadTracks(withMediaType: .audio).first else {
      throw DJError.unavailable
    }
    let length = try await asset.load(.duration).seconds
    guard (3...600).contains(length) else { throw DJError.length }
    let (buffer, signature) = try decode(asset, track: track, duration: length)
    try Task.checkCancellation()
    let duration = buffer.duration
    guard duration >= 3, abs(duration - length) < 1.5,
      song.durationMS <= 0 || duration >= Double(song.durationMS) / 1000 - 3
    else { throw DJError.incomplete }
    let wave = buffer.waveform()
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
    let request = AutoMixAnalysisRequest(
      songID: song.id,
      source: PlaybackSource(url: url, bitrate: source.bitrate, format: source.format),
      duration: duration, isDownloaded: true)
    await progress("正在分析开头节拍")
    let start = try await measure(request, wave: wave, tail: false)
    var end = start
    if duration > 32 {
      await progress("正在分析结尾节拍")
      end = try await measure(request, wave: wave, tail: true)
    }
    var key: String?
    var genre: String?
    if let metadata = try? await asset.load(.metadata) {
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

  private func measure(_ request: AutoMixAnalysisRequest, wave: [Float], tail: Bool) async throws
    -> DJGrid?
  {
    var model: DJGrid.Model?
    if let a = try? await analyzer.djWindow(request, tail: tail), a.finalAllZeroSegmentCount == 0 {
      let down = a.downbeats.filter { a.downbeatActivation(at: $0) >= 0.15 }
      model = DJGrid.Model(bpm: a.bpm, confidence: a.confidence, beats: a.beats, downbeats: down)
    }
    try Task.checkCancellation()
    let grid = DJGrid.measure(wave, tail: tail, model: model)
    try Task.checkCancellation()
    return grid
  }

  private func decode(_ asset: AVURLAsset, track: AVAssetTrack, duration: Double) throws -> (
    DJBuffer, String
  ) {
    let reader = try AVAssetReader(asset: asset)
    let output = AVAssetReaderTrackOutput(
      track: track,
      outputSettings: [
        AVFormatIDKey: kAudioFormatLinearPCM, AVSampleRateKey: 44100.0, AVNumberOfChannelsKey: 2,
        AVLinearPCMBitDepthKey: 16, AVLinearPCMIsFloatKey: false,
        AVLinearPCMIsBigEndianKey: false, AVLinearPCMIsNonInterleaved: false,
      ])
    guard reader.canAdd(output),
      let pcm = DJBuffer(reserving: Int(min(duration + 1.5, 600) * 44100))
    else { throw DJError.audio }
    reader.add(output)
    guard reader.startReading() else { throw DJError.unavailable }
    defer { if reader.status == .reading { reader.cancelReading() } }
    var hash = SHA256()
    while let sample = output.copyNextSampleBuffer() {
      defer { CMSampleBufferInvalidate(sample) }
      try Task.checkCancellation()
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
    return (pcm, hash.finalize().map { String(format: "%02x", $0) }.joined())
  }
}

#if DEBUG && targetEnvironment(simulator)
  extension DJLoader {
    // Same AVAssetReader, BeatNet and render path as the app. Never contact a music service.
    func fixture(_ song: Song) async throws -> DJPrepared {
      let url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        .appendingPathExtension("caf")
      defer { try? FileManager.default.removeItem(at: url) }
      try writeTestPulses(url, bpm: 120 + song.id % 4)
      let clip = Song(id: song.id, name: song.name, artists: [], durationMS: 58000)
      return try await load(
        clip, source: PlaybackSource(url: url, bitrate: nil, format: "caf"), cached: nil
      ) { _ in }
    }

    private func writeTestPulses(_ url: URL, bpm: Int) throws {
      guard let format = AVAudioFormat(standardFormatWithSampleRate: 44100, channels: 2),
        let block = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: 44100),
        let channels = block.floatChannelData
      else { throw DJError.audio }
      let file = try AVAudioFile(forWriting: url, settings: format.settings)
      block.frameLength = 44100
      for second in 0..<58 {
        try Task.checkCancellation()
        for i in 0..<44100 {
          let beat = (Double(second) + Double(i) / 44100) * Double(bpm) / 60
          let pulse = Float(
            (beat - beat.rounded(.down)) < 0.02 ? (Int(beat) % 4 == 0 ? 0.35 : 0.15) : 0)
          channels[0][i] = pulse
          channels[1][i] = pulse
        }
        try file.write(from: block)
      }
    }
  }
#endif
