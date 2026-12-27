"""Run on macOS with the Swift toolchain. No account, music or network needed."""

from pathlib import Path
import subprocess
import tempfile
import textwrap
import unittest


ROOT = Path(__file__).resolve().parents[2]


def run_checks(sources):
    with tempfile.TemporaryDirectory() as tmp:
        executable = Path(tmp) / "checks"
        subprocess.run(
            ["swiftc", "-swift-version", "5", "-parse-as-library", "-O",
             *sources, "-o", executable],
            cwd=ROOT, check=True,
        )
        subprocess.run([executable], check=True, timeout=60)


class SmartShuffleTests(unittest.TestCase):
    def test_shuffle(self):
        queue = ROOT / "MeloX/Core/Playback/Queue"
        run_checks([
            queue / "PlaybackQueue.swift",
            queue / "PlaybackPersistence.swift",
            queue / "SmartShuffle.swift",
            ROOT / "Tests/Playback/SmartShuffleChecks.swift",
        ])

    def test_fork_lyrics_regression(self):
        # Reuse only the Fork's Swift fixture. Never execute its checkout,
        # patch or release steps against the current source tree.
        workflow = ROOT / ".github/workflows/melox-focus-9110603.yml"
        fixture = workflow.read_text(encoding="utf-8").split("<<'SWIFT'\n", 1)[1]
        fixture = textwrap.dedent(fixture.split("\n          SWIFT\n", 1)[0])
        core = ROOT / "MeloX/Core/Lyrics"
        modules = (
            "LyricModels TTMLDocument TTMLLyricParser LyricParser LyricDuetParser "
            "LyricVocalDurationEstimator LyricPhysicalSpringParameters LyricFocusCascadePlanner "
            "LyricPlaybackTimeline LyricSourceModels LyricsStore"
        )
        with tempfile.TemporaryDirectory() as tmp:
            test = Path(tmp) / "LyricsFocusRegression.swift"
            test.write_text(fixture, encoding="utf-8")
            run_checks([
                *(core / f"{module}.swift" for module in modules.split()),
                ROOT / "MeloX/Features/Player/Lyrics/Shared/LyricMovementTransition.swift",
                test,
            ])


if __name__ == "__main__":
    unittest.main()
