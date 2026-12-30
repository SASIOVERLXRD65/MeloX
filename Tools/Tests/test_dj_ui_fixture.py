"""Validate the real temporary test project and the four local signal references."""
import importlib.util
from contextlib import redirect_stdout
from io import StringIO
from pathlib import Path
import os
import plistlib
import shutil
import subprocess
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]


def load(name, relative):
    spec = importlib.util.spec_from_file_location(name, ROOT / relative)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


fixture = load("dj_ui_fixture", ".github/scripts/dj_ui_fixture.py")
signals = load("make_signals", "Tests/DJ/make_signals.py")


class DJFixtureChecks(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        temp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(temp.cleanup)
        cls.root = Path(temp.name)
        cls.audio = cls.root / "signals"
        cls.audio.mkdir()
        signals.make(cls.audio)

    def test_project_references_are_app_only(self):
        project = Path("MeloX.xcodeproj/project.pbxproj")
        scheme = Path("MeloX.xcodeproj/xcshareddata/xcschemes/MeloX.xcscheme")
        for path in (project, scheme, Path(".github/scripts/prepare_ipad_ui_tests.py"),
                     Path(".github/scripts/dj_ui_fixture.py")):
            (self.root / path).parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(ROOT / path, self.root / path)
        # Linux plutil cannot convert OpenStep. Use Foundation to read the
        # original file and substitute only that conversion for this platform.
        script = self.root / ".github/scripts/prepare_ipad_ui_tests.py"
        if sys.platform == "linux":
            converter = self.root / "convert.swift"
            converter.write_text("""
import Foundation
let obj = try PropertyListSerialization.propertyList(
    from: Data(contentsOf: URL(fileURLWithPath: CommandLine.arguments[1])), format: nil)
let xml = try PropertyListSerialization.data(fromPropertyList: obj, format: .xml, options: 0)
try xml.write(to: URL(fileURLWithPath: CommandLine.arguments[2]))
""")
            script.write_text(script.read_text().replace(
                '["plutil", "-convert", "xml1", "-o", str(converted), str(project)]',
                '["swift", "convert.swift", str(project), str(converted)]'))
        subprocess.run([sys.executable, str(script), str(self.audio)], check=True, cwd=self.root)
        objects = plistlib.loads((self.root / project).read_bytes())["objects"]
        owners = {}
        for value in objects.values():
            if value["isa"] != "PBXNativeTarget":
                continue
            for phase in value["buildPhases"]:
                if objects[phase]["isa"] != "PBXResourcesBuildPhase":
                    continue
                for build in objects[phase]["files"]:
                    ref = objects[build].get("fileRef", "")
                    if not ref.startswith("A11D01"):
                        continue
                    self.assertEqual(len(ref), 24)
                    self.assertEqual(objects[ref]["sourceTree"], "<absolute>")
                    path = Path(objects[ref]["path"])
                    self.assertEqual(path.parent, self.audio.resolve())
                    self.assertTrue(path.is_file())
                    owners.setdefault(value["name"], set()).add(path.name)
        self.assertEqual(owners, {"MeloX": set(fixture.FILES)})
        test = ET.parse(self.root / scheme).find("TestAction/Testables/TestableReference/BuildableReference")
        self.assertEqual(test.get("BlueprintName"), "MeloXTabletUITests")
        self.assertNotIn("A11D01", (ROOT / project).read_text())

    def test_missing_or_corrupt_resource_rejected(self):
        runner = load("runner", ".github/scripts/run_dj_ui.py")
        app = self.root / "DJDerived/Build/Products/Debug-iphonesimulator/MeloX.app"
        app.mkdir(parents=True)
        for name in fixture.FILES:
            shutil.copyfile(self.audio / name, app / name)
        def report(name):
            return self.root / name
        self.assertTrue(runner.verify_resources(self.root, report))
        with redirect_stdout(StringIO()):
            (app / "04-NoGrid.wav").write_bytes(b"")
            self.assertFalse(runner.verify_resources(self.root, report))
            (app / "04-NoGrid.wav").unlink()
            self.assertFalse(runner.verify_resources(self.root, report))

    def test_wrong_duration_rejected(self):
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            shutil.copyfile(self.audio / "04-NoGrid.wav", folder / "01-Pulse-120.wav")
            with self.assertRaises(ValueError):
                fixture.attach({"app": {"buildPhases": ["res"]},
                                "res": {"isa": "PBXResourcesBuildPhase"}}, "app", "group", folder)

    def test_preview_metadata_and_resolution(self):
        preview = (ROOT / "MeloX/App/DesignPreviewSupport.swift").read_text()
        methods = preview.split("enum MeloXDesignPreview {", 1)[1].split("static var lyricLines", 1)[0]
        swift = self.audio / "main.swift"
        swift.write_text("""
import Foundation
struct PlaybackSource { var url: URL; var bitrate: Int; var format: String }
struct Artist { var id: Int; var name: String }
struct Album { var id: Int; var name: String; var picURL: String }
struct Song {
    var id: Int; var name: String; var artists: [Artist]; var album: Album?; var durationMS: Int
}
enum MeloXDesignPreview {
""" + methods + """
}
let preview = MeloXDesignPreview.self
precondition(preview.djSource(for: 1) == nil)
if preview.usesDJSignals {
    precondition(preview.songs.count == 4)
    for song in preview.songs {
        let src = preview.djSource(for: song.id)!
        let size = try Data(contentsOf: src.url).count
        precondition(src.url.lastPathComponent == song.name + ".wav")
        precondition(size == song.durationMS * 44100 / 1000 * 4 + 44)
        precondition(song.album == nil)
    }
} else {
    precondition(preview.djSource(for: 900000) == nil)
    precondition(preview.songs.first?.durationMS == 214000)
}
""")
        exe = str(self.audio / "preview")
        if sys.platform == "darwin":
            contents = self.root / "Preview.app/Contents"
            (contents / "MacOS").mkdir(parents=True)
            (contents / "Resources").mkdir()
            (contents / "Info.plist").write_bytes(plistlib.dumps({
                "CFBundleExecutable": "preview", "CFBundleIdentifier": "local.sonora.previewcheck",
                "CFBundlePackageType": "APPL", "CFBundleVersion": "1"}))
            for name in fixture.FILES:
                shutil.copyfile(self.audio / name, contents / "Resources" / name)
            exe = str(contents / "MacOS/preview")
        subprocess.run(["swiftc", str(swift), "-o", exe], check=True)
        for enabled, dj in [("1", "1"), ("1", "0"), ("0", "1")]:
            subprocess.run([exe], env=dict(os.environ, MELOX_UI_PREVIEW=enabled, MELOX_DJ_SIGNAL=dj),
                           check=True)
