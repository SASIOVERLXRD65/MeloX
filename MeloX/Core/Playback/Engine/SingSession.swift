import AVFoundation
import AudioStreaming
import Demucs
import Observation

@MainActor @Observable
final class SingSession {
    enum Phase { case unavailable, idle, preparing, ready, failed }
    private(set) var phase: Phase = .unavailable
    private(set) var level: Float = 1
    private var url: URL?
    private var mix: AccompanimentMix?
    private var work: Task<Void, Never>?
    private var revision = 0

    func bind(url: URL, format: AVAudioFormat?, id: Int?) -> AccompanimentMix? {
        guard let id, LocalMusicLibrary.identifiers.contains(id), url.isFileURL,
              let format, format.isInterleaved, format.commonFormat == .pcmFormatFloat32,
              (1...2).contains(format.channelCount) else { return nil }
        let mix = AccompanimentMix(sampleRate: format.sampleRate)
        self.url = url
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
    }

    func cancel() {
        revision += 1
        work?.cancel()
        work = nil
        if phase == .preparing { phase = .idle }
    }

    func prepare() {
        guard let url, let mix, phase == .idle || phase == .failed else { return }
        phase = .preparing
        let token = revision
        work = Task { [weak self] in
            do {
                let samples = try await LocalSeparator.shared.backing(for: url)
                guard let self, self.revision == token, !Task.isCancelled else { return }
                mix.install(samples)
                self.phase = .ready
                self.work = nil
            } catch {
                guard let self, self.revision == token else { return }
                self.phase = .failed
                self.work = nil
            }
        }
    }

    func adjust(_ value: Float) {
        guard phase == .ready else { return }
        level = min(1, max(0, value))
        mix?.setVocals(level)
    }
}

private actor LocalSeparator {
    static let shared = LocalSeparator()

    init() {
        let caches = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
        DemucsEngine.configureCacheDirectory(caches.appendingPathComponent("SonoraDemucs"))
    }

    func backing(for url: URL) async throws -> [Float] {
        try Task.checkCancellation()
        let file = try AVAudioFile(forReading: url, commonFormat: .pcmFormatFloat32, interleaved: false)
        let format = file.processingFormat
        let channels = Int(format.channelCount)
        let rate = Int(format.sampleRate)
        let length = Int(file.length)
        guard (1...2).contains(channels), (8000...96000).contains(rate),
              length > 0, length <= 16_000_000 else { throw CocoaError(.fileReadUnsupportedScheme) }
        if !DemucsEngine.isDownloaded(.fourStem) { try await DemucsEngine.download(.fourStem) }
        try Task.checkCancellation()
        let engine = DemucsEngine()
        _ = try await engine.load(.fourStem)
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
