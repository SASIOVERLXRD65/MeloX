#if DEBUG && targetEnvironment(simulator)
import Foundation
import UIKit

/// Simulator UI checks use a local queue and original placeholder lyrics.
/// This code is excluded from device and Release builds.
enum MeloXDesignPreview {
    static var isEnabled: Bool {
        ProcessInfo.processInfo.environment["MELOX_UI_PREVIEW"] == "1"
    }

    static var usesDJSignals: Bool {
        isEnabled && ProcessInfo.processInfo.environment["MELOX_DJ_SIGNAL"] == "1"
    }

    // Same WAVs as Tests/DJ/make_signals.py. Only the temporary test project
    // references the resources. Never resolve these fixture IDs on a service.
    private static let djSources = [
        ("01-Pulse-120", 36_000), ("02-Pulse-125", 36_000),
        ("03-Pulse-118", 36_000), ("04-NoGrid", 8_000),
    ]

    static func djSource(for id: Int) -> PlaybackSource? {
        guard usesDJSignals else { return nil }
        return signalSource(for: id)
    }

    static func signalSource(for id: Int) -> PlaybackSource? {
        guard let index = djSources.indices.first(where: { 900_000 + $0 == id }),
              let url = Bundle.main.url(forResource: djSources[index].0, withExtension: "wav")
        else { return nil }
        return PlaybackSource(url: url, bitrate: 1_411_200, format: "wav")
    }

    static let covers = [
        "https://p2.music.126.net/HXfXIIBCk5w96MiY1Wdsqw==/109951171836610847.jpg",
        "https://p2.music.126.net/ltPnu_JI1o70hz1INwzFYg==/109951166557803274.jpg",
        "https://p2.music.126.net/e5cvcdgeosDKTDrkTfZXnQ==/109951166155165682.jpg",
    ]

    static var songs: [Song] {
        if usesDJSignals {
            return djSources.enumerated().map { index, item in
                Song(id: 900_000 + index, name: item.0,
                     artists: [Artist(id: 900_000, name: "Sonora")], durationMS: item.1)
            }
        }
        let names = ["此刻的音乐", "午后漫游", "夜色与旋律", "重新出发", "晴空", "晚安电台"]
        return names.enumerated().map { index, name in
            Song(
                id: 900_000 + index,
                name: name,
                artists: [Artist(id: 900_000, name: "MeloX")],
                album: Album(id: 900_000 + index, name: "音乐时刻", picURL: covers[index % covers.count]),
                durationMS: 214_000
            )
        }
    }

    static var lyricLines: [LyricLine] {
        ["让音乐陪着你", "走过明亮的午后", "留住此刻的旋律", "在每一次呼吸之间", "听见属于你的声音", "让今天慢一点"]
            .enumerated().map { index, text in
                LyricLine(time: Double(index * 12), duration: 12, text: text)
            }
    }

    // Only the debug simulator gets this album. Use the same local signals as the
    // audio checks, but enter through Home and the ordinary player.
    static var usesPlayerSignals: Bool {
        isEnabled && ProcessInfo.processInfo.environment["SONORA_PLAYER_SIGNALS"] == "1"
    }

    private static let coverPath: String? = {
        let url = URL.temporaryDirectory.appending(path: "SonoraTestArt.png")
        let renderer = UIGraphicsImageRenderer(size: CGSize(width: 320, height: 320))
        let data = renderer.pngData { context in
            UIColor(red: 0.04, green: 0.10, blue: 0.35, alpha: 1).setFill()
            context.fill(CGRect(x: 0, y: 0, width: 320, height: 320))
            UIColor.cyan.setFill()
            context.cgContext.fillEllipse(in: CGRect(x: 40, y: 40, width: 240, height: 240))
            UIColor.magenta.setFill()
            context.cgContext.fillEllipse(in: CGRect(x: 72, y: 124, width: 176, height: 176))
        }
        do {
            try data.write(to: url, options: .atomic)
            return url.absoluteString
        } catch { return nil }
    }()

    static let playerAlbum = Album(
        id: 903_000, name: "光谱练习", picURL: coverPath,
        artists: [Artist(id: 904_000, name: "Sonora")],
        publishTime: 1_735_689_600_000, size: djSources.count
    )

    static let playerSongs = djSources.enumerated().map { index, source in
        let guest = Artist(id: 904_001, name: "Luna")
        return Song(
            id: 900_000 + index, name: ["晨光", "午后", "暮色", "夜航"][index],
            artists: index == 1 ? playerAlbum.artists + [guest] : playerAlbum.artists,
            album: playerAlbum, durationMS: source.1
        )
    }

    static let playerPlaylist = Playlist(
        id: 905_000, name: "今日精选", coverURLString: coverPath,
        trackCount: playerSongs.count, tracks: playerSongs
    )

    static var toplist: Playlist {
        let tracks = (0..<12).map { index in
            Song(
                id: 901_000 + index,
                name: ["此刻的音乐", "午后漫游", "夜色与旋律", "重新出发", "晴空", "晚安电台"][index % 6],
                artists: [Artist(id: 900_000, name: "MeloX")],
                album: Album(id: 901_000 + index, name: "音乐时刻", picURL: usesDJSignals ? nil : covers[index % covers.count]),
                durationMS: 214_000
            )
        }
        return Playlist(
            id: 3778678,
            name: "热歌榜",
            coverURLString: usesDJSignals ? nil : "https://p1.music.126.net/0SUEG8yDACfx0Bw2MYFv4Q==/109951170048519512.jpg",
            playlistDescription: "云音乐热歌榜，每日更新。",
            trackCount: tracks.count,
            updateFrequency: "每日更新",
            toplistType: "hot",
            tracks: tracks,
            trackIDs: tracks.map { TrackReference(id: $0.id) }
        )
    }

    static var explorePlaylists: [Playlist] {
        let names = ["今天从旋律听起", "重温你的收藏", "私人雷达", "轻松一刻", "让今天的旋律慢一点，和你一起走过明亮的午后", "午后漫游", "夜晚的陪伴", "专注与放松", "流行新声", "心动旋律", "晚安电台", "晴空音乐"]
        return names.enumerated().map { index, title in
            Playlist(
                id: 902_000 + index,
                name: title,
                coverURLString: usesDJSignals ? nil : covers[index % covers.count],
                trackCount: 24,
                playCount: 35_000,
                copywriter: "为你推荐"
            )
        }
    }

    static var homeFallbacks: [HomeRecommendationSlot: HomeRecommendationFallback] {
        if usesPlayerSignals {
            return [
                .recommendedPlaylists: HomeRecommendationFallback(title: .standard, content: .playlists([playerPlaylist])),
                .recentlyTrending: HomeRecommendationFallback(title: .standard, content: .songs(playerSongs)),
            ]
        }
        let names = ["为你精选", "轻松时刻", "流行新声", "夜晚的陪伴", "专注与放松", "心动旋律"]
        let playlists = names.enumerated().map { index, name in
            Playlist(
                id: 900_000 + index,
                name: name,
                coverURLString: usesDJSignals ? nil : covers[index % covers.count],
                trackCount: 24,
                copywriter: "精选音乐 · 随时聆听"
            )
        }
        return [
            .recommendedPlaylists: HomeRecommendationFallback(title: .standard, content: .playlists(playlists)),
            .recentlyTrending: HomeRecommendationFallback(title: .standard, content: .songs(songs)),
        ]
    }
}
#endif
