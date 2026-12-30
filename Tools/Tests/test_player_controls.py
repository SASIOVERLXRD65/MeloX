"""Exercise the iOS transport actions and real queue with offline fakes."""

from pathlib import Path
import subprocess
import tempfile
import unittest

if __package__:
    from .test_playback_song_switch import ROOT, method
else:
    from test_playback_song_switch import ROOT, method


class PlayerControlsTests(unittest.TestCase):
    def test_transport_and_queue(self):
        core = ROOT / "MeloX/Core/Playback"
        source = (core / "Session/PlayerStore.swift").read_text()
        methods = (
            "var queue: [Song]", "var currentIndex:", "var unplayedQueueIndices:",
            "var upcomingQueueIndices:", "var playbackRequested:", "func togglePlayback(",
            "var canSelectPlaybackQuality:", "var availablePlaybackQualities:",
            "private func setLocalPlaybackIntent(", "func selectPlaybackQuality(",
            "func next(", "private func moveToNext(", "func playFromQueue(",
            "private func appendAutoplayRecommendationsIfNeeded(", "private func handlePlaybackEnded(",
            "func addToPlaybackQueue(", "func removeUpcomingQueueItem(", "private func publishQueueEdit(",
        )
        fixture = (ROOT / "Tests/Playback/PlayerControlChecks.swift").read_text()
        with tempfile.TemporaryDirectory() as tmp:
            main = Path(tmp) / "main.swift"
            main.write_text(fixture.replace("// PLAYER_ACTIONS", "\n".join(
                method(source, signature) for signature in methods
            )))
            executable = Path(tmp) / "checks"
            subprocess.run([
                "swiftc", "-parse-as-library", core / "Queue/PlaybackQueue.swift",
                core / "Queue/SmartShuffle.swift",
                core.parent / "Models/Music/SongAudioAvailability.swift",
                core.parent / "Settings/Playback/MusicQuality.swift",
                main, "-o", executable,
            ], check=True)
            subprocess.run([executable], check=True, timeout=15)

    def test_repeat_all_uses_the_same_indices_for_display_and_reordering(self):
        page = ROOT / "MeloX/Features/Player/NowPlaying/NowPlayingQueuePage.swift"
        entries = method(page.read_text(), "private var upcomingEntries:")
        self.assertIn("player.upcomingQueueIndices", entries)


if __name__ == "__main__":
    unittest.main()
