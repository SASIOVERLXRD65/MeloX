"""Check the independent Apple development identity without provisioning a team."""

import json
from pathlib import Path
import plistlib
import re
import struct
import unittest

ROOT = Path(__file__).resolve().parents[2]


class SonoraIdentityTests(unittest.TestCase):
    def test_companions_and_containers(self):
        project = (ROOT / "MeloX.xcodeproj/project.pbxproj").read_text()
        for name, suffix in [("MeloX", ""), ("MeloXWatch", ".watchkitapp"),
                             ("MeloXLyricsWidget", ".LyricsWidget"), ("MeloXDesktop", ".desktop")]:
            with self.subTest(name=name):
                info = plistlib.loads((ROOT / name / "Info.plist").read_bytes())
                self.assertEqual(info["CFBundleIdentifier"], "$(PRODUCT_BUNDLE_IDENTIFIER)")
                self.assertTrue(info["CFBundleDisplayName"].startswith("Sonora"))
                blocks = [b for b in project.split("buildSettings = {")
                          if f"INFOPLIST_FILE = {name}/Info.plist;" in b]
                self.assertEqual(len(blocks), 2)
                for block in blocks:
                    config = block.split("};", 1)[0]
                    self.assertIn(f"PRODUCT_BUNDLE_IDENTIFIER = Lxrd.Sonora{suffix};", config)
                    if name != "MeloXDesktop":
                        self.assertNotIn("CODE_SIGN_ENTITLEMENTS", config)
                    self.assertNotIn("iPhone Distribution", config)
                if name == "MeloXWatch":
                    self.assertEqual(info["WKCompanionAppBundleIdentifier"], "Lxrd.Sonora")
                if "CFBundleURLTypes" in info:
                    self.assertEqual(info["CFBundleURLTypes"][0]["CFBundleURLSchemes"], ["lxrd-sonora"])
        self.assertFalse(re.search(r"DEVELOPMENT_TEAM[^;]*=\s*[A-Z0-9]+;", project))

    def test_apple_icons(self):
        self.assertFalse((ROOT / "MeloX" / "AppIcon.icon").exists(),
                         "Legacy Icon Composer asset overrides the blue catalog icon")
        for app in ("MeloX", "MeloXWatch", "MeloXDesktop"):
            icons = ROOT / app / "Assets.xcassets/AppIcon.appiconset"
            for variant in json.loads((icons / "Contents.json").read_text())["images"]:
                if "filename" not in variant:
                    continue
                png = (icons / variant["filename"]).read_bytes()
                self.assertEqual(png[:8], b"\x89PNG\r\n\x1a\n")
                pixels = int(float(variant["size"].split("x")[0]) * int(variant.get("scale", "1x")[0]))
                self.assertEqual(struct.unpack(">II", png[16:24]), (pixels, pixels))
                self.assertEqual(png[25], 2, "RGB without alpha")


if __name__ == "__main__":
    unittest.main()
