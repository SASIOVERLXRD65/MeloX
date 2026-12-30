import Foundation

extension NeteaseAPI {
    func recordRecentPlayback(songID: Int, sourceID: Int) async throws {
        let logs = try playbackLog("startplay", [
            "id": String(songID), "type": "song",
            "mainsite": "1", "mainsiteWeb": "1", "content": "id=\(sourceID)"
        ])
        try await sendPlaybackLog(logs)
    }

    // The duration event follows @neteaseapireborn/api/module/scrobble.js.
    func recordPlaybackDuration(songID: Int, sourceID: Int, time: Int) async throws {
        guard time > 0 else { return }
        #if os(macOS)
        let logs = try playbackLog("play", [
            "download": 0, "end": "playend", "id": songID,
            "sourceId": sourceID, "time": time, "type": "song",
            "wifi": 0, "source": "list", "mainsite": 1, "content": ""
        ])
        let response: APIStatusResponse = try await client.weapi(
            "/api/feedback/weblog", data: ["logs": logs], retryEmptyResponse: false
        )
        try validate(responseCode: response.code, message: response.message)
        #else
        let logs = try playbackLog("play", [
            "download": 0, "end": "playend", "id": String(songID),
            "sourceId": sourceID, "time": time, "type": "song",
            "wifi": 0, "source": "list", "mainsite": "1",
            "mainsiteWeb": "1", "content": "id=\(sourceID)"
        ])
        try await sendPlaybackLog(logs)
        #endif
    }

    #if os(macOS)
    private typealias PlaybackReceipt = APIStatusResponse
    #else
    private struct PlaybackReceipt: Decodable {
        let code: Int
        let success: Bool?
    }
    #endif

    private func sendPlaybackLog(_ logs: String) async throws {
        let response: PlaybackReceipt = try await client.eapi(
            "/api/feedback/weblog",
            data: ["logs": logs],
            authenticated: true,
            domain: "https://clientlog.music.163.com",
            cookieOS: "osx"
        )
        #if os(macOS)
        try validate(responseCode: response.code, message: response.message)
        #else
        guard response.code == 200, response.success != false else {
            throw APIError.server(statusCode: response.code, message: "")
        }
        #endif
    }

    private func playbackLog(_ action: String, _ fields: [String: Any]) throws -> String {
        let data = try JSONSerialization.data(withJSONObject: [["action": action, "json": fields]])
        return String(decoding: data, as: UTF8.self)
    }
}
