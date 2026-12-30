
// The Python runner adds iOS-only request and search methods from the source tree.
import Foundation

enum L10n {
    static func string(_ key: String) -> String { key }
    static func format(_ key: String, _ values: CVarArg...) -> String { key }
}

struct AccountProfile: Codable { let id: Int; var nickname = "Test" }
struct AccountDetail: Codable { let profile: AccountProfile }
struct Artist: Codable { let id: Int }
struct Album: Codable { let id: Int; let name: String }
struct Song: Codable {
    let id: Int
    var name = "Synthetic"
    var artistText = "Actor"
    var album: Album?
    var isPodcastProgram = false
}
struct UserSummary: Codable { let userID: Int; let nickname: String }
struct Playlist: Codable {
    let id: Int
    var name = "Favorites"
    var coverURLString: String?
    var creator: UserSummary?
    var tracks: [Song] = []
    var trackCount = 251
    var trackIDs: [Song] = (1...100).map { Song(id: $0) }
    mutating func removeSong(id: Int) {}
}
struct Podcast: Codable { let id: Int; var isSubscribed: Bool }
struct PodcastPage { let podcasts: [Podcast]; let totalCount: Int?; let hasMore: Bool }
enum LoadingPhase: Equatable { case loaded, loading, failed(String) }
enum ContentFeature { case podcasts, listeningHistory }
final class SongFavoriteWrite {
    var desired: Bool
    init(desired: Bool) { self.desired = desired }
    func finish() {}
}
final class AppSettings {
    var cookie = "fixture"
    func clearAccount() { cookie = "" }
    func isContentFeatureEnabled(_ feature: ContentFeature) -> Bool { false }
}
final class PageContentCache {
    var saved: LibraryContentSnapshot?
    func value(for key: String) async -> LibraryContentSnapshot? { saved }
    func store(_ snapshot: LibraryContentSnapshot, for key: String) async { saved = snapshot }
    func removeAccount(cookie: String) async { saved = nil }
}

final class LocalClient {
    var primary = #"{"code":200,"profile":null}"#
    var legacy = #"{"code":200,"profile":{"id":7,"nickname":"Test"}}"#
    var ids = [1, 0] + Array(1...251)
    var likeRequests = 0
    func eapi<T: Decodable>(_ path: String, data: [String: Any] = [:], authenticated: Bool) async throws -> T {
        precondition(authenticated)
        let payload: String
        switch path {
        case "/api/w/nuser/account/get": payload = primary
        case "/api/nuser/account/get": payload = legacy
        case "/api/song/like/get":
            likeRequests += 1
            payload = #"{"code":200,"ids":\#(ids)}"#
        default: fatalError("Unexpected request")
        }
        return try JSONDecoder().decode(T.self, from: Data(payload.utf8))
    }
}

final class NeteaseAPI {
    let client = LocalClient()
    let pageContentCache = PageContentCache()
    var liked = Playlist(id: 1)
    var pages: [Int] = []
    var failureAt: Int?
    var onRequest: (() -> Void)?
    func userDetail(userID: Int) async throws -> AccountDetail { AccountDetail(profile: .init(id: userID)) }
    func userPlaylists(userID: Int) async throws -> [Playlist] { [liked] }
    func playlist(id: Int, trackLimit: Int) async throws -> Playlist { liked }
    func songDetails(ids: [Int]) async throws -> [Song] {
        precondition((1...100).contains(ids.count))
        pages.append(ids[0])
        onRequest?()
        await Task.yield()
        if ids.first == failureAt { throw APIError.invalidResponse }
        return ids.reversed().compactMap { id in
            if id == 55 { return nil }
            if id == 251 {
                return Song(id: id, name: "Ｃａｆé", artistText: "歌手", album: Album(id: 5, name: "合成专辑"))
            }
            return Song(id: id)
        }
    }
    func subscribedAlbums() async throws -> [Album] { [] }
    func subscribedArtists() async throws -> [Artist] { [] }
    func subscribedPodcasts(offset: Int = 0, limit: Int) async throws -> PodcastPage { fatalError() }
    func recentSongs() async throws -> [Song] { fatalError() }
    func setSongLiked(id: Int, isLiked: Bool) async throws {}
    func setPlaylistSubscribed(id: Int, isSubscribed: Bool) async throws { fatalError() }
    func setArtistFollowed(id: Int, isFollowed: Bool) async throws { fatalError() }
    func setAlbumSubscribed(id: Int, isSubscribed: Bool) async throws { fatalError() }
    func setPodcastSubscribed(id: Int, isSubscribed: Bool) async throws { fatalError() }
    func deletePlaylist(id: Int) async throws { fatalError() }
    func createPlaylist(name: String, isPrivate: Bool) async throws -> Playlist { fatalError() }
    func addSong(id: Int, toPlaylistID: Int) async throws { fatalError() }
    func removeSong(id: Int, fromPlaylistID: Int) async throws { fatalError() }
}

final class FavoriteSearch {
    let library: LibraryStore
    var normalizedSearchQuery = "cafe  歌手 专辑"
    var searchPreparationID: UUID?
    var searchReloadToken = 0
    init(_ library: LibraryStore) { self.library = library }

    func checkInitialLoad() async {
        let before = searchRequest
        await prepareSearchResults()
        await library.refresh()
        precondition(!before.canLoadMore && before != searchRequest && searchRequest.canLoadMore)
    }

    func checkFailedPage() async {
        await prepareSearchResults()
        precondition(isSearchIncomplete && library.favoriteSongsLoadMoreError != nil)
        precondition(displayedSongs.isEmpty && library.favoriteSongsNextOffset == 100)
        precondition(!isPreparingSearchResults)
        let failedRequest = searchRequest
        searchReloadToken += 1
        precondition(searchRequest != failedRequest)
    }

    func checkResults() async {
        await prepareSearchResults()
        precondition(!isSearchIncomplete && displayedSongs.map(\.id) == [251])
        normalizedSearchQuery = "cafe 不存在"
        precondition(displayedSongs.isEmpty)
        normalizedSearchQuery = ""
        precondition(displayedSongs.map(\.id) == (1...251).filter { $0 != 55 })
    }

}

@main struct IOSFavorites {
    static func main() async throws {
        let settings = AppSettings()
        let api = NeteaseAPI()
        let library = LibraryStore(api: api, settings: settings)
        let search = FavoriteSearch(library)
        await search.checkInitialLoad()
        precondition(library.profile?.id == 7 && library.favoriteSongTotalCount == 251)
        precondition(api.client.likeRequests == 1 && api.pages == [1])
        precondition(library.showsFavoriteIndicator(for: Song(id: 251)))
        precondition(!library.showsFavoriteIndicator(for: Song(id: 999)))
        library.toggle(song: Song(id: 999))
        precondition(library.showsFavoriteIndicator(for: Song(id: 999)))
        library.toggle(song: Song(id: 999))
        precondition(!library.showsFavoriteIndicator(for: Song(id: 999)))
        api.failureAt = 101
        await search.checkFailedPage()
        api.failureAt = nil
        await search.checkResults()
        precondition(api.pages == [1, 101, 101, 201])
        print("PASS: truncated IDs, deduplication, missing metadata, ordered pages, search retry and last-page match")

        await library.refresh(force: true)
        let first = Task { await library.loadRemainingFavoriteSongs() }
        let second = Task { await library.loadRemainingFavoriteSongs() }
        await first.value
        await second.value
        precondition(!library.hasMoreFavoriteSongs && api.pages.suffix(3) == [1, 101, 201])
        await library.refresh(force: true)
        api.onRequest = {
            api.onRequest = nil
            library.setSongLiked(Song(id: 5), isLiked: false)
        }
        await library.loadRemainingFavoriteSongs()
        precondition(!library.hasMoreFavoriteSongs && library.favoriteSongs.count == 249)
        precondition(!library.contains(song: Song(id: 5)))
        await library.refresh(force: true)
        api.onRequest = { settings.cookie = "other-fixture" }
        do {
            _ = try await library.favoriteSongsForPlayback()
            fatalError("Returned stale queue for switched account")
        } catch is CancellationError {}
        api.onRequest = nil
        settings.cookie = "fixture"
        print("PASS: joined requests, edit during paging and account change during queue preparation")

        for response in [#"{"code":503}"#, #"{"code":200}"#, #"{"code":200,"account":{"id":7}}"#] {
            api.client.legacy = response
            await library.refresh(force: true)
            precondition(library.isLoggedIn && library.profile?.id == 7 && library.errorMessage != nil)
        }
        for response in [#"{"code":301}"#, #"{"code":401}"#, #"{"code":200,"account":null,"profile":null}"#] {
            settings.cookie = "fixture"
            api.client.legacy = response
            await library.refresh(force: true)
            precondition(!library.isLoggedIn && library.profile == nil && library.favoriteSongs.isEmpty)
        }
        print("PASS: account fallback, transient server and profile errors, explicit sign-out")

        let coldAPI = NeteaseAPI()
        let coldLibrary = LibraryStore(api: coldAPI, settings: AppSettings())
        let validAccount = coldAPI.client.legacy
        coldAPI.client.legacy = #"{"code":503}"#
        await coldLibrary.refresh()
        guard case .failed = coldLibrary.phase else { fatalError("No account retry state") }
        precondition(coldLibrary.isLoggedIn && coldLibrary.profile == nil)
        coldAPI.client.legacy = validAccount
        coldAPI.failureAt = 1
        await coldLibrary.refresh(force: true)
        precondition(!coldLibrary.hasCurrentFavoriteStatus && coldLibrary.favoriteSongsLoadMoreError != nil)
        coldAPI.failureAt = nil
        await coldLibrary.refresh(force: true)
        precondition(coldLibrary.hasCurrentFavoriteStatus && coldLibrary.favoriteSongsLoadMoreError == nil)
        precondition(coldLibrary.favoriteSongsNextOffset == 100)
        print("PASS: first sign-in without cache, first-page error, successful retry")
    }
}
