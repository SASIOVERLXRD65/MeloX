import Foundation
import Observation

struct Song {
    let id: Int
    var isPodcastProgram = false
}

// Test the production membership and local mutation methods without the network or disk.
@Observable final class LibraryFixture {
    var settings = Settings()
    struct Settings { var cookie = "current" }
    var loadedCookie: String? = "current"
    var favoriteStatusCookie: String? = "current"
    var favoriteSongIDs: [Int] = []
    var favoriteSongIDSet: Set<Int> = []
    var favoriteSongs: [Song] = []
    var favoriteSongsNextOffset = 0
    var favoriteSongTotalCount = 0
    func persistContentInBackground() {}

    // LIBRARY_METHODS

    func set(_ song: Song, liked: Bool) {
        setLocalSong(song, isLiked: liked)
    }
}

@main struct FavoriteIndicatorChecks {
    static func main() {
        let library = LibraryFixture()
        let song = Song(id: 42)
        let duplicate = Song(id: 42)
        let flag = DispatchSemaphore(value: 0)
        for row in [song, duplicate] {
            withObservationTracking {
                precondition(!library.showsFavoriteIndicator(for: row))
            } onChange: { flag.signal() }
        }
        library.set(song, liked: true)
        for _ in 0..<2 { precondition(flag.wait(timeout: .now() + 1) == .success) }
        precondition(library.showsFavoriteIndicator(for: duplicate))
        precondition(!library.showsFavoriteIndicator(for: Song(id: 43)))
        precondition(!library.showsFavoriteIndicator(for: Song(id: 42, isPodcastProgram: true)))
        library.settings.cookie = "other"
        precondition(!library.showsFavoriteIndicator(for: song))
        library.favoriteStatusCookie = nil
        precondition(!library.showsFavoriteIndicator(for: song))
        library.settings.cookie = ""
        precondition(!library.showsFavoriteIndicator(for: song))
        library.settings.cookie = "current"
        precondition(library.showsFavoriteIndicator(for: song))
        library.set(duplicate, liked: false)
        precondition(!library.showsFavoriteIndicator(for: song))
        print("PASS: multiple observers, like/unlike, account change and podcast exclusion")
    }
}
