"""One build, two isolated DJ UI runs. Keep forensic evidence even on exit 65."""

import hashlib
import json
from pathlib import Path
import re
import time
import shutil
import subprocess
import sys


METHODS = ("testDJFromMainTab", "testDJFromNowPlaying")
ONLY = tuple(f"-only-testing:MeloXTabletUITests/MeloXTabletUITests/{m}" for m in METHODS)


def select_devices(inventory, reports):
    """Select by model and OS, never by simctl array order or boot state."""
    phones, tablets = [], []
    for runtime, items in inventory["devices"].items():
        match = re.search(r"\.iOS-(27(?:-\d+)*)$", runtime)
        if not match:
            continue
        version = tuple(map(int, match[1].split("-")))
        for device in items:
            if not device.get("isAvailable", True):
                continue
            name = device["name"]
            info = {"name": name, "runtime": runtime, "udid": device["udid"]}
            model = re.fullmatch(r"iPhone (\d+)( Pro Max| Plus| Pro)?", name)
            if model:
                family = {None: 0, " Pro": 1, " Plus": 2, " Pro Max": 3}[model[2]]
                phones.append(((name == "iPhone 18 Pro Max", family, int(model[1]), version), info))
            elif name.startswith("iPad Pro "):
                chip = re.search(r"\(M(\d+)\)", name)
                tablets.append((("13-inch" in name, int(chip[1]) if chip else 0, version), info))
    if not phones or not tablets:
        raise ValueError("Missing a conventional iPhone or iPad Pro on iOS 27. No Duo fallback.")
    picks = [max(group, key=lambda x: (x[0], x[1]["udid"]))[1] for group in (phones, tablets)]
    (reports / "quick-effects-devices.txt").write_text("".join(d["udid"] + "\n" for d in picks))
    (reports / "dj-devices.json").write_text(json.dumps(picks, indent=2))
    for item in picks:
        print(item["name"], item["runtime"], item["udid"], flush=True)
    return picks


def boot(udid, report):
    """Wait for SpringBoard before XCTest starts. Don't erase, reboot or retry."""
    try:
        with report("boot.log").open("wb") as log:
            rc = subprocess.run(["xcrun", "simctl", "bootstatus", udid, "-b"], stdout=log,
                                stderr=subprocess.STDOUT, timeout=120).returncode
    except subprocess.TimeoutExpired:
        rc = 124
    except OSError as exc:
        report("boot.log").write_text(str(exc))
        rc = 127
    report("boot-exit.txt").write_text(f"{rc}\n")
    return rc


def trace(udid, report, started):
    """Read only the current synthetic DEBUG run's own timing file."""
    try:
        container = subprocess.run(["xcrun", "simctl", "get_app_container", udid, "Lxrd.Sonora", "data"],
                                   capture_output=True, timeout=15, check=True)
        path = Path(container.stdout.decode().strip()) / "Library/Caches/SonoraDJ-steps.log"
        if path.is_symlink() or path.stat().st_mtime < started or path.stat().st_size > 1024 * 1024:
            raise ValueError("No fresh fixture trace")
        lines = [line for line in path.read_text().splitlines() if line.startswith("[DJ ")]
        if lines:
            report("stages.log").write_text("\n".join(lines) + "\n")
            print(*lines[-8:], sep="\n", flush=True)
    except (subprocess.SubprocessError, OSError, ValueError) as exc:
        print("Fixture timings unavailable", type(exc).__name__, flush=True)


def classify(report, passed):
    if passed:
        return "passed"
    evidence = "\n".join(report(f).read_text(errors="replace") for f in (
        "xcodebuild.log", "summary.json", "activities.json", "menu-activities.json",
        "test-details.json", "menu-test-details.json") if report(f).exists())
    if "handleStalledWait:" in evidence or "XCTWaiter(StallHandling)" in evidence:
        observed = report("stages.log").is_file() or "[DJ UI]" in evidence or "DJ · " in evidence
        return "xctest-stalled-after-dj-activity" if observed else "xctest-stalled-no-dj-activity"
    if "DJ preparation stalled" in evidence or "DJ preparation failed" in evidence:
        return "dj-preparation"
    return "test-or-infrastructure-failure-see-xcresult"


def run(args, output):
    with output.open("wb") as log:
        try:
            result = subprocess.run(args, stdout=log, stderr=subprocess.STDOUT)
        except OSError as exc:
            log.write(str(exc).encode())
            return 127
    return result.returncode


def case_identifier(tree, method):
    if isinstance(tree, dict):
        if method in (tree.get("name") or "") and tree.get("nodeIdentifier"):
            return tree["nodeIdentifier"]
        tree = list(tree.values())
    if isinstance(tree, list):
        for child in tree:
            found = case_identifier(child, method)
            if found:
                return found
    return None


def inspect(bundle, report, scratch, device):
    """Missing optional attachments must not prevent reading assertions, or vice versa."""
    def query(kind, *extra, prefix=""):
        path = report(prefix + kind + ".json")
        args = ["xcrun", "xcresulttool", "get", "test-results", kind, "--path", str(bundle), *extra]
        try:
            result = subprocess.run(args, capture_output=True, timeout=40)
            if result.stderr:
                report(prefix + kind + ".stderr.txt").write_bytes(result.stderr)
            if result.returncode:
                raise RuntimeError(f"xcresulttool {kind} returned {result.returncode}")
            path.write_bytes(result.stdout)
            return json.loads(result.stdout)
        except (OSError, subprocess.TimeoutExpired, RuntimeError, ValueError) as exc:
            print(exc, flush=True)
            return None

    summary = query("summary")
    tests = query("tests")
    verified = set()
    for method in METHODS:
        identifier = case_identifier(tests, method)
        if identifier:
            verified.add(identifier)
        else:
            identifier = f"MeloXTabletUITests/{method}()"
        prefix = "menu-" if method == "testDJFromNowPlaying" else ""
        query("test-details", "--test-id", identifier, prefix=prefix)
        query("activities", "--test-id", identifier, prefix=prefix)
    if isinstance(summary, dict):
        for failure in summary.get("testFailures") or []:
            print(device, "assertion", failure.get("failureText", failure), flush=True)

    dest = scratch / (bundle.stem + "-attachments")
    args = ["xcrun", "xcresulttool", "export", "attachments", "--path", str(bundle),
            "--output-path", str(dest)]
    try:
        if run(args, report("attachments.log")) == 0:
            manifest = dest / "manifest.json"
            shutil.copyfile(manifest, report("attachments.json"))
            for test in json.loads(manifest.read_text()):
                for item in test.get("attachments", []):
                    name = item.get("suggestedHumanReadableName") or item.get("name") or ""
                    filename = Path(item.get("exportedFileName") or "").name
                    source = dest / filename
                    if not source.is_file() or source.suffix.lower() not in {".png", ".jpg", ".jpeg", ".heic"}:
                        continue
                    if name.startswith("dj-") or item.get("isAssociatedWithFailure"):
                        shutil.copyfile(source, report(filename))
    except (OSError, AttributeError, ValueError, TypeError) as exc:
        print("Screenshot export unavailable", exc, flush=True)

    if not isinstance(summary, dict):
        return False
    devices = {x["device"]["deviceId"] for x in summary.get("devicesAndConfigurations", [])}
    return (devices == {device} and summary.get("passedTests") == len(verified) == len(METHODS)
            and summary.get("failedTests") == 0 and summary.get("skippedTests") == 0)


def verify_resources(scratch, report):
    # Only the simulator build contains fixtures. Verify the bytes before spending
    # time booting either simulator, even if Xcode reported a successful compile.
    signals = scratch / "signals"
    products = scratch / "DJDerived/Build/Products"
    names = sorted(signals.glob("*.wav"))
    apps = list(products.glob("*-iphonesimulator/MeloX.app"))
    try:
        if len(names) != 4 or len(apps) != 1:
            raise ValueError(f"Expected four signals and one simulator app, found {names} and {apps}")
        checksums = {}
        for path in names:
            expected = hashlib.sha256(path.read_bytes()).hexdigest()
            actual = hashlib.sha256((apps[0] / path.name).read_bytes()).hexdigest()
            if expected != actual:
                raise ValueError(f"Unexpected PCM content in {path.name}")
            checksums[path.name] = actual
        report("signals.json").write_text(json.dumps(checksums, indent=2))
        return True
    except (OSError, ValueError) as exc:
        report("signals-error.txt").write_text(str(exc))
        print("Simulator fixture check failed", exc, flush=True)
        return False


def main(scratch, reports):
    devices = (reports / "quick-effects-devices.txt").read_text().splitlines()
    if len(set(devices)) != 2 or len(devices) != 2 or not all(devices):
        raise ValueError("Expected one iPhone and one iPad simulator")
    options = ["-project", "MeloX.xcodeproj", "-scheme", "MeloX",
               "-derivedDataPath", str(scratch / "DJDerived"), "-parallel-testing-enabled", "NO",
               "CODE_SIGNING_ALLOWED=NO", "CODE_SIGNING_REQUIRED=NO"]
    failures = []
    for name, action, udid in [("build", "build-for-testing", devices[0]),
                               ("iphone", "test-without-building", devices[0]),
                               ("ipad", "test-without-building", devices[1])]:
        def report(suffix, prefix=name):
            return reports / f"dj-{prefix}-{suffix}"

        print(name, action, udid, flush=True)
        bundle = scratch / (name + ".xcresult")
        args = ["xcodebuild", action, *options, "-destination", f"platform=iOS Simulator,id={udid}",
                "-resultBundlePath", str(bundle)]
        if name != "build":
            boot_code = boot(udid, report)
            if boot_code:
                print(name, "simulator unavailable before XCTest", boot_code, flush=True)
                report("classification.txt").write_text("simulator-boot-failed\n")
                report("validation.txt").write_text("fail\n")
                failures.append(boot_code)
                continue
            args.extend(ONLY)
        started = time.time()
        rc = run(args, report("xcodebuild.log"))
        # Persist xcodebuild status first, even if the result bundle is missing or corrupt.
        report("exit.txt").write_text(f"{rc}\n")
        print(name, "xcodebuild exit", rc, flush=True)
        if name != "build":
            trace(udid, report, started)
        valid = name == "build"
        if name == "build" and not rc and (scratch / "signals").exists():
            valid = verify_resources(scratch, report)
        if bundle.is_dir() and name != "build":
            try:
                valid = inspect(bundle, report, scratch, udid)
            except Exception as exc:
                print(name, "Could not parse xcresult", exc, flush=True)
        if name != "build":
            reason = classify(report, valid and rc == 0)
            report("classification.txt").write_text(reason + "\n")
            print(name, reason, flush=True)
        if rc or not valid:
            if rc:
                failures.append(rc)
            print(name, "validation failed", flush=True)
            print(report("xcodebuild.log").read_text(errors="replace")[-4000:], flush=True)
            if bundle.is_dir():
                try:
                    shutil.make_archive(str(report("xcresult")), "zip", scratch, bundle.name)
                except (OSError, ValueError) as exc:
                    print(name, "Raw result archive unavailable", exc, flush=True)
            else:
                print(name, "No result bundle was produced", flush=True)
            if name == "build":
                return rc or 1
        report("validation.txt").write_text("pass\n" if valid and rc == 0 else "fail\n")
    if failures:
        return failures[0]
    passed = all((reports / f"dj-{family}-validation.txt").read_text().strip() == "pass"
                 for family in ("iphone", "ipad"))
    return 0 if passed else 1


if __name__ == "__main__":
    if sys.argv[1] == "select":
        select_devices(json.load(sys.stdin), Path(sys.argv[2]))
    else:
        sys.exit(main(*map(Path, sys.argv[1:])))
