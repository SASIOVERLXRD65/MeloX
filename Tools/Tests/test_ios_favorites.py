"""Compile the iOS library and its production request methods with a metadata-only client."""
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]


def section(path, start, end):
    source = (ROOT / path).read_text()
    first = source.index(start)
    return source[first:source.index(end, first)]


class IOSFavorites(unittest.TestCase):
    def test_library_and_search(self):
        api = "MeloX/Core/Networking/NeteaseAPI.swift"
        view = "MeloX/Features/Library/LibrarySongsView.swift"
        methods = [
            section(api, start, end)
            for start, end in (
                ("func accountProfile(", "func userDetail("),
                ("func likedSongIDs(", "func userPlaylists("),
                ("func songDetailsPage(", "func songComments("),
                ("func songDetailsCollection(", "func audioMatches("),
                ("func validate(responseCode:", "private func securePlaybackURL("),
            )
        ]
        production = [
            "import Foundation",
            section(api, "enum APIError:", "@MainActor"),
            section("MeloX/Core/Models/Networking/APIResponses.swift",
                    "struct AccountResponse:", "struct UserPlaylistsResponse:"),
            section("MeloX/Features/Library/LibrarySearchFiltering.swift",
                    "func filterFavoriteSongs(", "func filterLibraryPlaylists("),
            section(view, "private struct LibrarySongSearchRequest:", "\n}") + "\n}",
            "extension NeteaseAPI {", *methods, "}",
            "extension FavoriteSearch {",
            section(view, "private var isSearching:", "private var heartModeButton:"),
            section(view, "private func prepareSearchResults(", "private func startHeartMode("),
            "}",
        ]
        with tempfile.TemporaryDirectory() as tmp:
            test_file = Path(tmp) / "Favorites.swift"
            test_file.write_text("\n".join(production) + (ROOT / "Tests/Search/iOSFavorites.swift").read_text())
            executable = Path(tmp) / "favorites"
            subprocess.run([
                "swiftc", "-parse-as-library", "-swift-version", "5",
                "-default-isolation", "MainActor", "-module-cache-path", tmp, str(test_file),
                "MeloX/Core/Library/LibraryStore.swift",
                "MeloX/Core/Library/LibraryContentSnapshot.swift",
                "MeloX/Core/Models/Music/SongCollectionPage.swift",
                *(["-use-ld=lld"] if sys.platform == "linux" else []),
                "-o", str(executable),
            ], cwd=ROOT, check=True, timeout=120)
            subprocess.run([str(executable)], check=True, timeout=30)


if __name__ == "__main__":
    unittest.main()
