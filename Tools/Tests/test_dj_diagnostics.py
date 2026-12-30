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
        self.missing_menu = False
        self.boot_codes = {}
        self.booted = []

    def run_process(self, args, **kwargs):
        if args[:3] == ["xcrun", "simctl", "bootstatus"]:
            self.assertEqual(args[-1], "-b")
            self.booted.append(args[3])
            return subprocess.CompletedProcess(args, self.boot_codes.get(args[3], 0))
        if args[:3] == ["xcrun", "simctl", "get_app_container"]:
            self.assertEqual(args[4:], ["Lxrd.Sonora", "data"])
            return subprocess.CompletedProcess(args, 0, str(self.root / args[3]).encode(), b"")
        bundle = Path(args[args.index("-resultBundlePath" if args[0] == "xcodebuild" else "--path") + 1])
        name = bundle.stem
        rc = self.codes.get(name, 0)
        if args[0] == "xcodebuild":
            self.calls.append((name, args[1]))
            if name != "build":
                self.assertTrue(set(runner.ONLY).issubset(args))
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
            output = dict(passedTests=len(runner.METHODS) - int(bool(rc)), failedTests=int(bool(rc)), skippedTests=0,
                          devicesAndConfigurations=[{"device": {"deviceId": device}}],
                          testFailures=[{"failureText": "expected failure sentinel"}] if rc else [])
        elif args[4] == "tests":
            output = {"testNodes": [{"name": method + "()", "nodeIdentifier": method}
                                    for method in runner.METHODS if not self.missing_menu or "Main" in method]}
        else:
            self.assertTrue(any(method in args[-1] for method in runner.METHODS))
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
        for kind in ("summary", "tests", "test-details", "activities", "menu-test-details", "menu-activities"):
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

    def test_select_devices_by_model_runtime_and_availability(self):
        def inventory(*names):
            return [{"udid": n, "name": n} for n in names]
        devices = {
            "sim.iOS-27-1": inventory("iPhone 18 Pro Max", "iPad Pro 11-inch (M5)"),
            "sim.iOS-27-2": inventory("iPhone Duo", "iPhone 17 Pro Max", "iPhone 18 Pro",
                                      "iPad Pro 13-inch (M4)", "iPad Pro 13-inch (M5)"),
            "sim.iOS-26-3": inventory("iPhone 18 Pro Max"),
        }
        with redirect_stdout(io.StringIO()):
            picks = runner.select_devices({"devices": devices}, self.reports)
            self.assertEqual([d["name"] for d in picks], ["iPhone 18 Pro Max", "iPad Pro 13-inch (M5)"])
            self.assertEqual(json.loads((self.reports / "dj-devices.json").read_text()), picks)
            devices["sim.iOS-27-1"][0]["isAvailable"] = False
            self.assertEqual(runner.select_devices({"devices": devices}, self.reports)[0]["name"],
                             "iPhone 17 Pro Max")
            with self.assertRaises(ValueError):
                runner.select_devices({"devices": {"sim.iOS-27-2": inventory(
                    "iPhone Duo", "iPhone 13 mini", "iPad Pro 13-inch (M5)")}}, self.reports)

    def test_each_method_required_even_if_pass_count_matches(self):
        self.missing_menu = True
        self.assertEqual(self.execute(), 1)

    def test_unbootable_destination_not_retried_or_counted_as_business_failure(self):
        self.boot_codes["phone-test"] = 70
        self.assertEqual(self.execute(), 70)
        self.assertEqual(self.booted, ["phone-test", "tablet-test"])
        self.assertEqual(self.calls, [("build", "build-for-testing"), ("ipad", "test-without-building")])
        self.assertEqual((self.reports / "dj-iphone-classification.txt").read_text().strip(),
                         "simulator-boot-failed")
        self.assertFalse((self.reports / "dj-iphone-exit.txt").exists())

    def test_distinguish_runner_stall_and_app_timing_evidence(self):
        def report(name):
            return self.reports / name
        report("xcodebuild.log").write_text("-[XCTWaiter(StallHandling) handleStalledWait:]")
        self.assertEqual(runner.classify(report, False), "xctest-stalled-no-dj-activity")
        trace = self.root / "phone-test/Library/Caches/SonoraDJ-steps.log"
        trace.parent.mkdir(parents=True)
        trace.write_text("ignored\n[DJ 0.12 +0.02s] A · test\n")
        with patch.object(runner.subprocess, "run", side_effect=self.run_process), redirect_stdout(io.StringIO()):
            runner.trace("phone-test", report, 0)
        self.assertEqual(report("stages.log").read_text(), "[DJ 0.12 +0.02s] A · test\n")
        self.assertEqual(runner.classify(report, False), "xctest-stalled-after-dj-activity")
        report("xcodebuild.log").write_text("DJ preparation stalled at A")
        self.assertEqual(runner.classify(report, False), "dj-preparation")
