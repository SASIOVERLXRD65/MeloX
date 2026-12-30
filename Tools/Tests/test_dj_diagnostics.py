"""Fault-inject only subprocess boundaries. These are not simulator results."""

from contextlib import redirect_stdout
import importlib.util
import io
import json
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch
import zipfile

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("dj_runner", ROOT / ".github/scripts/run_dj_ui.py")
runner = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(runner)


class DJDiagnosticsTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.scratch = self.root / "scratch"
        self.scratch.mkdir()
        self.reports = self.root / "reports"
        self.reports.mkdir()
        (self.reports / "quick-effects-devices.txt").write_text("phone-test\ntablet-test\n")
        self.calls = []
        self.codes = {}
        self.missing = False
        self.corrupt = False
        self.mismatch = False

    def run_process(self, args, **kwargs):
        bundle = Path(args[args.index("-resultBundlePath" if args[0] == "xcodebuild" else "--path") + 1])
        name = bundle.stem
        rc = self.codes.get(name, 0)
        if args[0] == "xcodebuild":
            self.calls.append((name, args[1]))
            if name != "build":
                self.assertIn(runner.ONLY, args)
            if not self.missing:
                bundle.mkdir()
                (bundle / "data").write_text("sentinel")
            return subprocess.CompletedProcess(args, rc)
        if self.corrupt:
            return subprocess.CompletedProcess(args, 1, b"", b"unavailable")
        if args[2] == "export":
            folder = Path(args[-1])
            folder.mkdir()
            items = [{"suggestedHumanReadableName": "dj-failure-entry", "exportedFileName": "failure.png"},
                     {"suggestedHumanReadableName": "unrelated", "exportedFileName": "unrelated.png"}]
            (folder / "manifest.json").write_text(json.dumps([{"attachments": items}]))
            for item in items:
                (folder / item["exportedFileName"]).write_bytes(b"sentinel")
            return subprocess.CompletedProcess(args, 0)
        device = "phone-test" if name == "iphone" or self.mismatch else "tablet-test"
        if args[4] == "summary":
            output = dict(passedTests=int(not rc), failedTests=int(bool(rc)), skippedTests=0,
                          devicesAndConfigurations=[{"device": {"deviceId": device}}],
                          testFailures=[{"failureText": "expected failure sentinel"}] if rc else [])
        elif args[4] == "tests":
            output = {"testNodes": [{"name": runner.METHOD, "nodeIdentifier": "caseid"}]}
        else:
            self.assertEqual(args[-1], "caseid")
            output = {"kind": args[4]}
        return subprocess.CompletedProcess(args, 0, json.dumps(output).encode(), b"")

    def execute(self):
        with patch.object(runner.subprocess, "run", side_effect=self.run_process), redirect_stdout(io.StringIO()):
            return runner.main(self.scratch, self.reports)

    def test_failure_keeps_details_status_and_other_destination(self):
        self.codes["iphone"] = 65
        self.assertEqual(self.execute(), 65)
        self.assertEqual(self.calls, [("build", "build-for-testing"), ("iphone", "test-without-building"),
                                      ("ipad", "test-without-building")])
        self.assertEqual((self.reports / "dj-iphone-exit.txt").read_text(), "65\n")
        self.assertEqual((self.reports / "dj-ipad-validation.txt").read_text(), "pass\n")
        for kind in ("summary", "tests", "test-details", "activities"):
            self.assertTrue((self.reports / f"dj-iphone-{kind}.json").exists())
        self.assertTrue((self.reports / "dj-iphone-failure.png").exists())
        self.assertFalse((self.reports / "dj-iphone-unrelated.png").exists())
        with zipfile.ZipFile(self.reports / "dj-iphone-xcresult.zip") as z:
            self.assertEqual(z.read("iphone.xcresult/data"), b"sentinel")

    def test_broken_export_does_not_hide_exit_codes(self):
        self.codes = {"iphone": 65, "ipad": 70}
        self.corrupt = True
        self.assertEqual(self.execute(), 65)
        self.assertEqual((self.reports / "dj-ipad-exit.txt").read_text(), "70\n")
        self.assertTrue((self.reports / "dj-ipad-xcresult.zip").exists())

    def test_missing_bundle_still_records_status(self):
        self.codes["ipad"] = 65
        self.missing = True
        self.assertEqual(self.execute(), 65)
        self.assertEqual(len(self.calls), 3)

    def test_cannot_count_the_same_device_twice(self):
        self.mismatch = True
        self.assertEqual(self.execute(), 1)

    def test_compile_failure_skips_unrunnable_tests(self):
        self.codes["build"] = 70
        self.assertEqual(self.execute(), 70)
        self.assertEqual(len(self.calls), 1)

    def test_two_verified_passes(self):
        self.assertEqual(self.execute(), 0)
        self.assertFalse(any(self.reports.glob("*.zip")))
