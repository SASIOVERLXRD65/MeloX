import Foundation

/// A missing album artist denotes a regular playlist. An album with incomplete
/// metadata still has its own header, so its rows do not repeat the artwork.
struct CollectionTrackPresentation {
    let albumArtist: String?
    let prefersArtwork: Bool

    var isAlbum: Bool { albumArtist != nil }
    var showsArtwork: Bool { !isAlbum && prefersArtwork }

    func showsArtist(_ artist: String) -> Bool {
        guard let albumArtist else { return true }
        return artist.trimmingCharacters(in: .whitespacesAndNewlines)
            != albumArtist.trimmingCharacters(in: .whitespacesAndNewlines)
    }
}
