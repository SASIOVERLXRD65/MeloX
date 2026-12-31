import AVFoundation
import AudioStreaming
import Demucs
import Observation

@MainActor @Observable
final class SingSession {
    enum Phase { case unavailable, idle, checking, preparing, ready, failed }
    private(set) var phase: Phase = .unavailable
    private(set) var level: Float = 1
    private var url: URL?
    private var mix: AccompanimentMix?
    private var work: Task<Void, Never>?
    private var revision = 0

    private(set) var reason = "当前音源尚未就绪"
    private var rate = 0
    private var channels = 0
    var busy: Bool { phase == .checking || phase == .preparing }

    func bind(input: SingInput, format: AVAudioFormat?) -> AccompanimentMix? {
        clear()
        switch input {
        case .playbackOnly: reason = "音源未提供人声分离授权"; return nil
        case .protectedMedia: reason = "受保护或保护状态未知的音源无法分离"; return nil
        case .missingMaster: reason = "音源缺少授权的同步分析音轨"; return nil
        case .authorizedFile(let file):
            guard file.isFileURL else { reason = "缺少可解码的授权文件"; return nil }
            url = file
        }
        guard let format, format.isInterleaved, format.commonFormat == .pcmFormatFloat32,
              (1...2).contains(format.channelCount), (8000...96000).contains(format.sampleRate) else {
            reason = "无法解码或声道、采样率不受支持"
            url = nil
            return nil
        }
        rate = Int(format.sampleRate)
        channels = Int(format.channelCount)
        let mix = AccompanimentMix(sampleRate: format.sampleRate)
        self.mix = mix
        phase = .idle
        return mix
    }

    func clear() {
        cancel()
        url = nil
        mix = nil
        level = 1
        phase = .unavailable
        reason = "当前音源尚未就绪"
    }

    func cancel() {
        revision += 1
        work?.cancel()
        work = nil
        if busy { phase = url == nil ? .unavailable : .idle }
    }

    func prepare() {
        guard let url, let mix, phase == .idle || phase == .failed else { return }
        phase = .checking
        let token = revision
        work = Task { [weak self] in
            guard let self, self.revision == token else { return }
            do {
                try SingModel.configure()
                try Task.checkCancellation()
                self.phase = .preparing
                let samples = try await LocalSeparator.shared.backing(for: url, rate: self.rate, channels: self.channels)
                guard self.revision == token, !Task.isCancelled else { return }
                mix.install(samples)
                self.phase = .ready
            } catch {
                guard self.revision == token else { return }
                self.reason = (error as? SingFailure)?.message ?? "分离失败，轻点重试。原曲继续播放"
                self.phase = .failed
            }
            self.work = nil
        }
    }

    func adjust(_ value: Float) {
        guard phase == .ready else { return }
        level = min(1, max(0, value))
        mix?.setVocals(level)
    }
}

nonisolated enum SingFailure: Error {
    case missingModel, unsupported, decode, load
    var message: String {
        switch self {
        case .missingModel: "缺少完整的内置模型，请安装含模型的版本"
        case .unsupported: "音轨过长或与播放格式不匹配，无法分离"
        case .decode: "授权音轨无法解码，请检查文件访问权限后重试"
        case .load: "内置模型加载失败，轻点重试"
        }
    }
}

@MainActor private enum SingModel {
    static func configure(bundle: Bundle = .main) throws {
        let url = bundle.bundleURL.appendingPathComponent("htdemucs.safetensors")
        guard (try? url.resourceValues(forKeys: [.fileSizeKey]).fileSize) == 84_030_696
        else { throw SingFailure.missingModel }
        DemucsEngine.configureCacheDirectory(url.deletingLastPathComponent())
        guard DemucsEngine.isDownloaded(.fourStem) else { throw SingFailure.missingModel }
    }
}

private actor LocalSeparator {
    static let shared = LocalSeparator()

    func backing(for url: URL, rate expectedRate: Int, channels expectedChannels: Int) async throws -> [Float] {
        try Task.checkCancellation()
        guard let file = try? AVAudioFile(forReading: url, commonFormat: .pcmFormatFloat32, interleaved: false)
        else { throw SingFailure.decode }
        let format = file.processingFormat
        let channels = Int(format.channelCount)
        let rate = Int(format.sampleRate)
        let length = Int(file.length)
        guard (1...2).contains(channels), (8000...96000).contains(rate),
              length > 0, length <= 16_000_000 else { throw SingFailure.unsupported }
        guard channels == expectedChannels, rate == expectedRate else {
            throw CocoaError(.fileReadCorruptFile)
        }
        try Task.checkCancellation()
        let engine = DemucsEngine()
        do { _ = try await engine.load(.fourStem) } catch { throw SingFailure.load }
        var backing = [Float](repeating: 0, count: length * channels)
        // Bound GPU and decode memory. Include context on both sides of each retained region.
        for start in stride(from: 0, to: length, by: rate * 20) {
            try Task.checkCancellation()
            let end = min(length, start + rate * 20)
            let first = max(0, start - rate)
            let count = min(length, end + rate) - first
            file.framePosition = AVAudioFramePosition(first)
            guard let buffer = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: AVAudioFrameCount(count))
            else { throw CocoaError(.fileReadCorruptFile) }
            try file.read(into: buffer)
            guard Int(buffer.frameLength) == count, let pcm = buffer.floatChannelData else {
                throw CocoaError(.fileReadCorruptFile)
            }
            let stems = try await engine.separate(
                left: Array(UnsafeBufferPointer(start: pcm[0], count: count)),
                right: Array(UnsafeBufferPointer(start: pcm[channels - 1], count: count)),
                sampleRate: UInt32(rate)
            )
            guard Set(stems.map(\.kind)) == [.drums, .bass, .other, .vocals], stems.count == 4 else {
                throw CocoaError(.fileReadCorruptFile)
            }
            for stem in stems where stem.kind != .vocals {
                guard stem.left.count == count, stem.right.count == count else { throw CocoaError(.fileReadCorruptFile) }
                for frame in start..<end {
                    let i = frame - first
                    if channels == 1 {
                        backing[frame] += (stem.left[i] + stem.right[i]) * 0.5
                    } else {
                        backing[frame * 2] += stem.left[i]
                        backing[frame * 2 + 1] += stem.right[i]
                    }
                }
            }
        }
        guard backing.allSatisfy(\.isFinite) else { throw CocoaError(.fileReadCorruptFile) }
        return backing
    }
}
