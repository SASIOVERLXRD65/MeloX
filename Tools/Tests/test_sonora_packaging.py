"""Exercise rejection paths on in-memory ZIP fixtures. No signed or installable files."""

from contextlib import redirect_stdout
from io import BytesIO, StringIO
import json
from pathlib import Path
import plistlib
import runpy
import struct
import zlib
import unittest
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[2]
VERIFY = runpy.run_path(str(ROOT / ".github/scripts/check_sonora_dj_ipa.py"))
REV = "a" * 40


def mock_icon(size, rgb):
    """A real tiny-to-device-size RGB PNG with the desired color, no external asset."""
    def chunk(kind, data):
        return (struct.pack(">I", len(data)) + kind + data
                + struct.pack(">I", zlib.crc32(kind + data) & 0xffffffff))
    rows = (b"\0" + bytes(rgb) * size) * size
    return (b"\x89PNG\r\n\x1a\n"
            + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 2, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(rows)) + chunk(b"IEND", b""))


def validate(watch=True, payload=True, revision=REV, companion="Lxrd.Sonora",
             root="Lxrd.Sonora", marker=b"now-playing-dj-console ui.navigation.dj",
             signed=False, beatnet=True, fixture=None, icons=True,
             phone_rgb=(150, 180, 225), pad_rgb=(150, 180, 225)):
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
            if not path and icons:
                info.update({
                    "CFBundleIcons": {"CFBundlePrimaryIcon": {
                        "CFBundleIconName": "AppIcon", "CFBundleIconFiles": ["AppIcon60x60"]}},
                    "CFBundleIcons~ipad": {"CFBundlePrimaryIcon": {
                        "CFBundleIconName": "AppIcon",
                        "CFBundleIconFiles": ["AppIcon60x60", "AppIcon76x76"]}},
                })
                archive.writestr(base + "AppIcon60x60@2x.png", mock_icon(120, phone_rgb))
                archive.writestr(base + "AppIcon76x76@2x~ipad.png", mock_icon(152, pad_rgb))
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


    def test_compiled_icon_rejection(self):
        for case in [dict(icons=False), dict(phone_rgb=(255, 60, 30)),
                     dict(pad_rgb=(255, 60, 30))]:
            with self.subTest(case=case), self.assertRaises(ValueError):
                validate(**case)
