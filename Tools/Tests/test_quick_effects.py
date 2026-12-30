"""Run the app's effect preferences without a SwiftUI host or playback engine."""
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]


class QuickEffectsTests(unittest.TestCase):
    def test_shared_preferences_and_legacy_eq(self):
        center = (ROOT / "MeloXShared/Playback/AudioEffectCenter.swift").read_text()
        manager = center[center.index("@MainActor"):center.index("struct AudioEffectCenterView")]
        presets = (ROOT / "vendor/AudioStreaming/Sources/AudioStreaming/Effects/Effects.swift").read_text()
        cases = presets[presets.index("public enum SoundEffectPreset"):presets.index("  public func parameters")]
        # Isolate defaults from the host and exercise the real manager with no decks attached.
        source = """
import Foundation
import Observation

enum L10n { static func string(_ key: String) -> String { key } }
final class AdaptiveDeck { var songID: Int?; func useBeat(_ bpm: Double) {} }
final class AudioEqualizerProcessor { let adaptive = AdaptiveDeck(); func refresh() {} }
struct AudioAnalysisCache {
    static let shared = Self()
    var mood: Self { self }
    func prepare() async -> Bool { false }
}
#if os(Linux)
struct NSHashTable<Element> {
    static func weakObjects() -> Self { Self() }
    var allObjects: [Element] { [] }
    func add(_ element: Element) { fatalError("Unexpected playback") }
}
#endif
let suite = UUID().uuidString
let storage = UserDefaults(suiteName: suite)!
""" + cases + "}\n" + manager.replace("UserDefaults.standard", "storage") + """
@main struct Check {
    @MainActor static func main() {
        defer { storage.removePersistentDomain(forName: suite) }
        precondition(!AudioEffectStateManager().moodEnabled)
        let eq = AudioEqualizerPreferences(defaults: storage)
        eq.isEnabled = true
        eq.setGain(3.5, for: .khz1)
        eq.setPreamp(-2)
        let curve = eq.configuration
        storage.set(true, forKey: "effects.mood.enabled")
        let settings = AudioEffectStateManager.shared
        precondition(settings.moodEnabled && settings.mode == .custom)
        settings.mode = .intelligent
        settings.strength = 0.37
        settings.warmth = -0.25
        settings.compare = true
        let player = AudioEffectStateManager.shared
        precondition(player === settings && player.compare && player.moodEnabled)
        var applied = AudioEqualizerConfiguration.disabled
        var applications = 0
        func applyCurve() {
            applied = eq.configuration
            applications += 1
        }
        player.select(.vocal, eq: eq, applyEqualizer: applyCurve)
        precondition(!player.compare && !player.usesEqualizer(eq))
        precondition(eq.configuration == curve && applications == 0)
        let restored = AudioEffectStateManager()
        precondition(restored.mode == .vocal && restored.strength == 0.37)
        precondition(restored.moodEnabled && restored.warmth == -0.25 && !restored.compare)
        player.moodEnabled = false
        precondition(!AudioEffectStateManager().moodEnabled)
        // The effects sheet can be used without opening the EQ settings page.
        eq.isEnabled = false
        player.compare = true
        player.select(.custom, eq: eq, applyEqualizer: applyCurve)
        precondition(!player.compare && player.usesEqualizer(eq))
        precondition(applied == curve && applications == 1)
        player.select(.bass, eq: eq, applyEqualizer: applyCurve)
        precondition(!player.usesEqualizer(eq) && eq.configuration == curve)
        player.select(.custom, eq: eq, applyEqualizer: applyCurve)
        precondition(player.usesEqualizer(eq) && applied == curve && applications == 2)
        precondition(AudioEffectStateManager().usesEqualizer(eq))
        player.resetEffects()
        let defaults = AudioEffectStateManager()
        precondition(defaults.mode == .original && defaults.strength == 0.5)
        precondition(defaults.warmth == 0 && !defaults.moodEnabled && !defaults.usesEqualizer(eq))
        precondition(AudioEqualizerPreferences(defaults: storage).configuration == curve)
        let optIn = AudioEffectStateManager()
        optIn.select(.intelligent, eq: eq, applyEqualizer: applyCurve)
        precondition(!optIn.moodEnabled && !optIn.checkingModel)
        optIn.moodEnabled = true
        precondition(optIn.checkingModel)
    }
}
"""
        with tempfile.TemporaryDirectory() as tmp:
            harness = Path(tmp) / "Preferences.swift"
            harness.write_text(source)
            binary = Path(tmp) / "check"
            linker = ["-use-ld=lld"] if sys.platform == "linux" else []
            subprocess.run(["swiftc", *linker, "-swift-version", "5", "-parse-as-library",
                            ROOT / "MeloX/Core/Settings/Playback/AudioEqualizerPreferences.swift",
                            harness, "-o", binary], check=True)
            subprocess.run([binary], check=True, timeout=15)
