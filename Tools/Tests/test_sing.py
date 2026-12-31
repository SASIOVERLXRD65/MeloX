"""Test the actual render mixer and session using synthetic PCM and a stub inference actor."""
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]
PLAYER = ROOT / "MeloX/Features/Player/NowPlaying"
ENGINE = ROOT / "MeloX/Core/Playback/Engine"
AUDIO = ROOT / "vendor/AudioStreaming/Sources/AudioStreaming/Streaming/AudioPlayer"


class SingTests(unittest.TestCase):
    def test_entry(self):
        controls = (PLAYER / "NowPlayingBottomControls.swift").read_text()
        self.assertLess(controls.index("NowPlayingLyricsUtilityControls("), controls.index("NowPlayingProgressControl("))
        utilities = controls.split("if hasTranslations || hasRomanizations", 1)[1]
        self.assertLess(utilities.index("NowPlayingLyricsLanguageButton("), utilities.index("Spacer()"))
        self.assertLess(utilities.index("Spacer()"), utilities.index("SingControl()"))
        control = (PLAYER / "SingControl.swift").read_text()
        self.assertIn("expanded ? 84 : 44", control)
        self.assertIn("height: 44, alignment: .bottom", control)
        self.assertIn("active.adjust(0.35)", control)
        self.assertNotIn(".sheet(", control)
        self.assertIn("accompaniment: sing.bind", (ENGINE / "AudioPlaybackDeck.swift").read_text())
        self.assertIn("accompaniment.render", (AUDIO / "Processors/AudioPlayerRenderProcessor.swift").read_text())

    def test_session(self):
        session = (ENGINE / "SingSession.swift").read_text().split("private actor LocalSeparator")[0]
        session = session.replace("import AVFoundation", "import Foundation").replace("import AudioStreaming", "").replace("import Demucs", "")
        with tempfile.TemporaryDirectory() as tmp:
            main = Path(tmp) / "main.swift"
            main.write_text(session + (ROOT / "Tests/Playback/SingChecks.swift").read_text())
            exe = Path(tmp) / "sing"
            subprocess.run(["swiftc", "-parse-as-library", *(["-use-ld=lld"] if sys.platform == "linux" else []),
                            AUDIO / "AccompanimentMix.swift", main, "-o", exe], check=True)
            subprocess.run([exe], check=True, timeout=10)
