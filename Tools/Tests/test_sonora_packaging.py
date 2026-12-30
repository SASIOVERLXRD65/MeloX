"""Exercise rejection paths on in-memory ZIP fixtures. No signed or installable files."""

from contextlib import redirect_stdout
from io import BytesIO, StringIO
import json
from pathlib import Path
import plistlib
import runpy
import unittest
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[2]
VERIFY = runpy.run_path(str(ROOT / ".github/scripts/check_sonora_dj_ipa.py"))
REV = "a" * 40


def validate(watch=True, payload=True, revision=REV, companion="Lxrd.Sonora",
             root="Lxrd.Sonora", marker=b"now-playing-dj-console ui.navigation.dj", signed=False, beatnet=True, fixture=None):
    stream = BytesIO()
    base = "Payload/MeloX.app/"
    with ZipFile(stream, "w") as archive:
        archive.writestr(base + "ReleaseNotes.json", json.dumps({"sourceRevision": revision}))
        if beatnet:
            archive.writestr(base + "BeatNetBDA.mlmodelc/data", b"test")
        archive.writestr(base + "MeloXMoodNet.mlmodelc/data", b"test")
        archive.writestr(base + "MeloXMood-LICENSE.txt", b"Apache License")
        archive.writestr(base + "Signalsmith-LICENSE.txt", b"Signalsmith Audio")
        if fixture:
            archive.writestr(base + fixture, b"simulator-only")
        if signed:
            archive.writestr(base + "embedded.mobileprovision", b"denied")
        bundles = {"": root, "PlugIns/MeloXLyricsWidget.appex/": root + ".LyricsWidget"}
        if payload:
            bundles["Watch/MeloX Watch App.app/"] = root + ".watchkitapp"
        for path, identity in bundles.items():
            info = dict(CFBundleIdentifier=identity, CFBundleExecutable="placeholder",
                        CFBundleDisplayName="Sonora", WKCompanionAppBundleIdentifier=companion,
                        CFBundleShortVersionString="0", CFBundleVersion="0")
            archive.writestr(base + path + "Info.plist", plistlib.dumps(info))
            archive.writestr(base + path + "placeholder", b"." * 4200 + marker)
    with ZipFile(stream) as archive, redirect_stdout(StringIO()):
        return VERIFY["check"](archive, REV, watch)


class SonoraPackagingTests(unittest.TestCase):
    def test_same_main(self):
        self.assertEqual(validate(), validate(watch=False, payload=False))

    def test_invalid(self):
        for case in [dict(payload=False), dict(watch=False), dict(companion="moye.MeloX"),
                     dict(root="moye.MeloX"), dict(revision="c" * 40), dict(signed=True),
                     dict(marker=b"old"), dict(marker=b"now-playing-dj-console"), dict(beatnet=False),
                     dict(fixture="01-Pulse-120.wav"), dict(fixture="Sounds/04-NoGrid.wav"),
                     dict(fixture="PlugIns/MeloXTabletUITests.xctest/binary")]:
            with self.subTest(case=case):
                with self.assertRaises(ValueError):
                    validate(**case)
