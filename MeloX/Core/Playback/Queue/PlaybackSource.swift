import Foundation

// A provider may supply a licensed, timeline-identical local master for a stream.
// Never pass the playback URL or its credentials to the separator.
nonisolated enum SingInput: Equatable, Sendable {
    case playbackOnly
    case protectedMedia
    case missingMaster
    case authorizedFile(URL)

    static func provider(playback: URL, capabilities: [String], response: [String: Any],
                         asset: (String) throws -> URL) -> SingInput {
        guard let grant = response["sing"] as? [String: Any] else { return .playbackOnly }
        if grant["protection"] as? String != "clear" { return .protectedMedia }
        guard capabilities.contains("sing.separate"),
              grant["permission"] as? String == "onDeviceSeparation" else { return .playbackOnly }
        if playback.isFileURL { return .authorizedFile(playback) }
        guard playback.scheme?.lowercased() == "https",
              grant["timeline"] as? String == "identical",
              let uri = grant["master"] as? String, uri.hasPrefix("asset://"),
              let file = try? asset(uri), file.isFileURL else { return .missingMaster }
        return .authorizedFile(file)
    }
}

struct PlaybackSource: Equatable, Sendable {
    let url: URL
    let headers: [String: String]
    let bitrate: Int?
    let format: String?
    let folderAccess: LocalMusicFolderAccess?
    let quality: MusicQuality?
    let singInput: SingInput

    nonisolated init(
        url: URL,
        bitrate: Int?,
        format: String?,
        quality: MusicQuality? = nil,
        headers: [String: String] = [:],
        folderAccess: LocalMusicFolderAccess? = nil,
        singInput: SingInput = .playbackOnly
    ) {
        self.singInput = singInput
        self.folderAccess = folderAccess
        self.headers = headers
        self.url = url
        self.bitrate = bitrate
        self.format = format
        self.quality = quality
    }

    var preferredForwardBufferDuration: TimeInterval {
        guard !url.isFileURL else { return 0 }
        if quality?.prefersExtendedBuffering == true
            || (bitrate ?? 0) >= 1_000_000 {
            return 16
        }
        return 8
    }
}
