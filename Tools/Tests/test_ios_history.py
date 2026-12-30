"""Exercise the iOS playback entry points with a synthetic clock and no network."""
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

if __package__:
    from .test_playback_song_switch import ROOT, method
else:
    from test_playback_song_switch import ROOT, method


class HistoryTests(unittest.TestCase):
    def test_playback_reports(self):
        core = ROOT / "MeloX/Core"
        playback = core / "Playback"
        source = (playback / "Session/PlayerStore.swift").read_text()
        api = (core / "Networking/NeteaseAPI.swift").read_text()
        responses = (core / "Models/Networking/APIResponses.swift").read_text()
        fixture = (ROOT / "Tests/Playback/HistoryChecks.swift").read_text()
        fixture = fixture.replace("// PLAYER_ACTIONS", "\n".join(
            method(source, name) for name in (
                "func play(", "func playFromQueue(", "private func bindEngine(",
                "private func recordCurrentPlayback(", "private func recordCurrentPlaybackStartIfNeeded(",
                "private func handlePlaybackClockSample(", "private func handlePlaybackEnded(",
            )
        )).replace("// RECENT_REQUEST", method(api, "func recentSongs(")).replace(
            "// RECENT_MODELS", "\n".join(method(responses, "struct " + name + ":")
                                        for name in ("RecentSongsResponse", "RecentSongsData", "RecentSongItem"))
        )
        with tempfile.TemporaryDirectory() as tmp:
            main = Path(tmp) / "main.swift"
            main.write_text(fixture)
            executable = Path(tmp) / "checks"
            subprocess.run([
                "swiftc", "-parse-as-library", "-swift-version", "5", "-default-isolation", "MainActor",
                *(["-use-ld=lld"] if sys.platform == "linux" else []),
                playback / "Engine/AudioPlaybackClockSample.swift",
                playback / "Session/PlaybackHistoryRecorder.swift",
                ROOT / "MeloXShared/Playback/NeteasePlaybackReporting.swift",
                main, "-o", executable,
            ], check=True)
            subprocess.run([executable], check=True, timeout=25)


if __name__ == "__main__":
    unittest.main()
