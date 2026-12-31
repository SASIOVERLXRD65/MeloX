// Appended to the real session by test_sing.py. No media files or network.
enum LocalMusicLibrary { static let identifiers = -100 ..< -10 }
struct AVAudioFormat {
    enum Format { case pcmFormatFloat32 }
    let commonFormat = Format.pcmFormatFloat32
    let channelCount = 2
    let sampleRate = 8000.0
    let isInterleaved = true
}
private actor LocalSeparator {
    static let shared = LocalSeparator()
    func backing(for url: URL) async throws -> [Float] {
        if url.lastPathComponent == "fail" { throw CancellationError() }
        return (0..<2048).map { Float($0 % 13) / 100 }
    }
}
@main struct Checks {
    @MainActor static func main() async {
        let session = SingSession()
        let url = URL(fileURLWithPath: "/synthetic")
        let format = AVAudioFormat()
        precondition(session.bind(url: url, format: format, id: 42) == nil)
        precondition(session.bind(url: URL(string: "https://example.invalid")!, format: format, id: -11) == nil)
        let mix = session.bind(url: url, format: format, id: -11)!
        func read(_ offset: Int, frames: Int = 256) -> [Float] {
            var original = [Float](repeating: 0.5, count: frames * 2)
            mix.render(&original, offset: offset, frames: frames, channels: 2)
            return original
        }
        session.prepare()
        while session.phase == .preparing { await Task.yield() }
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
        let next = session.bind(url: url.appendingPathComponent("fail"), format: format, id: -12)!
        session.prepare()
        while session.phase == .preparing { await Task.yield() }
        precondition(session.phase == .failed && next !== mix && session.level == 1)
        session.prepare()
        session.clear()
        await Task.yield()
        precondition(session.phase == .unavailable)
        print("PASS: source gating, original, ramp, backing, seek/resume, half, reset, isolated decks, failure and cancellation")
    }
}
