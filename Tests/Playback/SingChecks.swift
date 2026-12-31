// Appended to the real session by test_sing.py. No media files or network.
enum DemucsEngine {
    enum Model { case fourStem }
    @MainActor static var directory: URL?
    @MainActor static func configureCacheDirectory(_ url: URL) { directory = url }
    @MainActor static func isDownloaded(_ model: Model) -> Bool {
        directory.map { FileManager.default.fileExists(atPath: $0.appendingPathComponent("htdemucs.safetensors").path) } ?? false
    }
}
struct AVAudioFormat {
    enum Format { case pcmFormatFloat32 }
    let commonFormat = Format.pcmFormatFloat32
    let channelCount = 2
    let sampleRate = 8000.0
    let isInterleaved = true
}
private actor LocalSeparator {
    static let shared = LocalSeparator()
    func backing(for url: URL, rate: Int, channels: Int) async throws -> [Float] {
        if url.lastPathComponent == "fail" { throw CancellationError() }
        return (0..<2048).map { Float($0 % 13) / 100 }
    }
}
@main struct Checks {
    @MainActor static func main() async {
        let session = SingSession()
        let url = URL(fileURLWithPath: "/synthetic")
        let format = AVAudioFormat()
        let stream = URL(string: "https://example.invalid/synthetic")!
        let caps = ["sing.separate"]
        let response = ["sing": ["permission": "onDeviceSeparation", "protection": "clear",
                                 "timeline": "identical", "master": "asset://mix.wav"]]
        let grant = SingInput.provider(playback: stream, capabilities: caps, response: response) { _ in url }
        precondition(grant == .authorizedFile(url))
        precondition(SingInput.provider(playback: stream, capabilities: [], response: response) { _ in url } == .playbackOnly)
        precondition(SingInput.provider(playback: stream, capabilities: caps, response: [:]) { _ in url } == .playbackOnly)
        precondition(SingInput.provider(playback: stream, capabilities: caps, response: response) { _ in stream } == .missingMaster)
        precondition(SingInput.provider(playback: url, capabilities: caps, response: response) { _ in url } == .authorizedFile(url))
        precondition(SingInput.provider(playback: stream, capabilities: caps, response: ["sing": ["protection":"drm"]]) { _ in url } == .protectedMedia)
        for denied: SingInput in [.playbackOnly, .protectedMedia, .missingMaster, .authorizedFile(stream)] {
            precondition(session.bind(input: denied, format: format) == nil)
            session.prepare()
            precondition(session.phase == .unavailable)
        }
        let mix = session.bind(input: grant, format: format)!
        let model = Bundle.main.bundleURL.appendingPathComponent("htdemucs.safetensors")
        session.prepare()
        while session.busy { await Task.yield() }
        precondition(session.phase == .failed && session.reason == SingFailure.missingModel.message)
        // Sparse size-only fixture in the isolated test executable directory.
        precondition(!FileManager.default.fileExists(atPath: model.path))
        precondition(FileManager.default.createFile(atPath: model.path, contents: nil))
        let handle = try! FileHandle(forWritingTo: model)
        try! handle.truncate(atOffset: 84_030_696)
        try! handle.close()
        defer { try? FileManager.default.removeItem(at: model) }
        func read(_ offset: Int, frames: Int = 256) -> [Float] {
            var original = [Float](repeating: 0.5, count: frames * 2)
            mix.render(&original, offset: offset, frames: frames, channels: 2)
            return original
        }
        session.prepare()
        while session.busy { await Task.yield() }
        precondition(session.phase == .ready && read(0).allSatisfy { $0 == 0.5 })
        session.adjust(0)
        let ramp = read(0)
        precondition(ramp[0] > 0.49 && ramp[510] == Float(510 % 13) / 100)
        let seek = read(311)
        precondition(seek == read(311) && seek[0] == Float(622 % 13) / 100)
        session.adjust(0.5)
        let half = read(0)
        precondition(abs(half[510] - (0.5 + ramp[510]) / 2) < 0.00001)
        session.adjust(1)
        _ = read(0)
        precondition(read(0).allSatisfy { $0 == 0.5 })
        session.clear()
        let next = session.bind(input: .authorizedFile(url.appendingPathComponent("fail")), format: format)!
        session.prepare()
        while session.busy { await Task.yield() }
        precondition(session.phase == .failed && next !== mix && session.level == 1)
        session.prepare()
        session.clear()
        await Task.yield()
        precondition(session.phase == .unavailable)
        print("PASS: source gating, original, ramp, backing, seek/resume, half, reset, isolated decks, failure and cancellation")
    }
}
