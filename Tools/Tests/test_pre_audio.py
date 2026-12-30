"""Exercise the same generated metadata, store and output model as the iOS build."""
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]


class PreAudioTests(unittest.TestCase):
    def test_album_row_keeps_one_favorite_indicator(self):
        source = (ROOT / "MeloX/Features/Playlist/PlaylistTrackList.swift").read_text()
        row = source.split("private struct PlaylistTrackRow: View", 1)[1]
        self.assertEqual(row.count("FavoriteSongIndicator("), 1)
        self.assertIn("\n            FavoriteSongIndicator(song: song)\n", row)

    def test_favorite_observation(self):
        source = (ROOT / "MeloX/Core/Library/LibraryStore.swift").read_text()
        methods = []
        for signature in ("var isLoggedIn:", "var hasCurrentFavoriteStatus:",
                          "func contains(song:", "func showsFavoriteIndicator(", "private func setLocalSong("):
            start = source.index(signature)
            end = source.index("\n    }", start)
            methods.append(source[start:end + 6])
        fixture = (ROOT / "Tests/Updates/FavoriteIndicatorChecks.swift").read_text()
        with tempfile.TemporaryDirectory() as tmp:
            harness = Path(tmp) / "Harness.swift"
            harness.write_text(fixture.replace("// LIBRARY_METHODS", "\n".join(methods)))
            executable = Path(tmp) / "favorites"
            subprocess.run(["swiftc", "-parse-as-library", *(["-use-ld=lld"] if sys.platform == "linux" else []), harness, "-o", executable], check=True)
            subprocess.run([executable], check=True, timeout=30)

    def test_offline_updates_and_output_labels(self):
        with tempfile.TemporaryDirectory() as tmp:
            bundle = Path(tmp) / "MeloX.bundle"
            bundle.mkdir()
            subprocess.run([
                sys.executable, ".github/scripts/generate_release_notes.py",
                "--platform", "ios", "--build-number", "9110604",
                "--notes", "Tests/Updates/StageNotes.md",
                "--output", bundle / "ReleaseNotes.json",
                "--markdown-output", bundle / "ReleaseNotes.md",
            ], cwd=ROOT, check=True)
            executable = Path(tmp) / "checks"
            subprocess.run([
                "swiftc", "-parse-as-library", "-swift-version", "5",
                "MeloX/Core/Updates/AppVersion.swift",
                "MeloX/Core/Updates/AppReleaseNotes.swift",
                "MeloX/Core/Updates/AppReleaseNotesStore.swift",
                "MeloX/Core/Playback/Session/PlaybackOutput.swift",
                "Tests/Updates/PreAudioChecks.swift", "-o", executable,
            ], cwd=ROOT, check=True)
            subprocess.run([executable, bundle], check=True, timeout=30)


if __name__ == "__main__":
    unittest.main()
