import Foundation

struct CollectionTrackPresentation {
    let albumArtist: String?
    let prefersArtwork: Bool
    var albumArtistIDs: [Int] = []
    var albumPictureID: Int64?
    var albumArtworkURL: URL?

    var isAlbum: Bool { albumArtist != nil }

    func showsArtwork(pictureID: Int64?, url: URL?) -> Bool {
        guard isAlbum else { return prefersArtwork }
        guard prefersArtwork, let url else { return false }
        if let albumPictureID, albumPictureID > 0, let pictureID, pictureID > 0 {
            return pictureID != albumPictureID
        }
        guard let albumArtworkURL else { return true }
        // NetEase can serve the same image from different CDN hosts and sizes.
        if url.host?.hasSuffix(".music.126.net") == true,
           albumArtworkURL.host?.hasSuffix(".music.126.net") == true {
            return url.path != albumArtworkURL.path
        }
        return url != albumArtworkURL
    }

    func showsArtist(_ artist: String, ids: [Int] = []) -> Bool {
        guard let albumArtist else { return true }
        let credit = artist.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !credit.isEmpty else { return false }
        if !albumArtistIDs.isEmpty, !ids.isEmpty,
           albumArtistIDs.allSatisfy({ $0 > 0 }), ids.allSatisfy({ $0 > 0 }) {
            return Set(ids) != Set(albumArtistIDs)
        }
        return credit != albumArtist.trimmingCharacters(in: .whitespacesAndNewlines)
    }
}
