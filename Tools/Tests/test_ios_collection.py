"""Check the iOS collection policy and screen geometry using production Swift."""
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]


class CollectionTests(unittest.TestCase):
    def test_album_and_playlist(self):
        with tempfile.TemporaryDirectory() as tmp:
            runner = Path(tmp) / "main.swift"
            runner.write_text("""
for artwork in [true, false] {
    let album = CollectionTrackPresentation(albumArtist: "Sonora", prefersArtwork: artwork)
    precondition(!album.showsArtwork && !album.showsArtist(" Sonora "))
    precondition(album.showsArtist("Sonora / Luna") && album.showsArtist("Luna"))
    let unknown = CollectionTrackPresentation(albumArtist: "", prefersArtwork: artwork)
    precondition(!unknown.showsArtwork && unknown.showsArtist("Luna"))
    let playlist = CollectionTrackPresentation(albumArtist: nil, prefersArtwork: artwork)
    precondition(playlist.showsArtwork == artwork && playlist.showsArtist("Sonora"))
}
print("PASS: album-only suppression, guest credits, regular playlist preferences")
""")
            binary = Path(tmp) / "rows"
            subprocess.run(["swiftc", ROOT / "MeloX/Features/MusicCollection/CollectionTrackPresentation.swift",
                            runner, "-o", binary], check=True)
            subprocess.run([binary], check=True)

    def test_layout_bounds(self):
        sources = [
            "MeloX/Features/Player/NowPlaying/Tablet/NowPlayingTabletLayout.swift",
            "MeloX/Features/MusicCollection/MusicCollectionDetailMetrics.swift",
            "MeloX/Features/Explore/ExploreFeaturedMetrics.swift",
            ".github/scripts/ValidateTabletLayout.swift",
        ]
        with tempfile.TemporaryDirectory() as tmp:
            files = []
            for name in sources:
                source = ROOT / name
                if sys.platform == "linux":
                    # CoreGraphics scalar and geometry types live in Foundation here.
                    path = Path(tmp) / source.name
                    path.write_text(source.read_text().replace("import CoreGraphics", "import Foundation"))
                    source = path
                files.append(source)
            binary = Path(tmp) / "layout"
            subprocess.run(["swiftc", *files, "-o", binary], check=True)
            subprocess.run([binary], check=True)


if __name__ == "__main__":
    unittest.main()
