"""One build, two isolated DJ UI runs. Keep forensic evidence even on exit 65."""

import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys


METHOD = "testDJFromNowPlaying"
CASE = f"MeloXTabletUITests/{METHOD}()"
ONLY = f"-only-testing:MeloXTabletUITests/MeloXTabletUITests/{METHOD}"


def run(args, output):
    with output.open("wb") as log:
        try:
            result = subprocess.run(args, stdout=log, stderr=subprocess.STDOUT)
        except OSError as exc:
            log.write(str(exc).encode())
            return 127
    return result.returncode


def case_identifier(tree):
    if isinstance(tree, dict):
        if METHOD in (tree.get("name") or "") and tree.get("nodeIdentifier"):
            return tree["nodeIdentifier"]
        tree = list(tree.values())
    if isinstance(tree, list):
        for child in tree:
            found = case_identifier(child)
            if found:
                return found
    return None


def inspect(bundle, report, scratch, device):
    """Missing optional attachments must not prevent reading assertions, or vice versa."""
    def query(kind, *extra):
        path = report(kind + ".json")
        args = ["xcrun", "xcresulttool", "get", "test-results", kind, "--path", str(bundle), *extra]
        try:
            result = subprocess.run(args, capture_output=True, timeout=40)
            if result.stderr:
                report(kind + ".stderr.txt").write_bytes(result.stderr)
            if result.returncode:
                raise RuntimeError(f"xcresulttool {kind} returned {result.returncode}")
            path.write_bytes(result.stdout)
            return json.loads(result.stdout)
        except (OSError, subprocess.TimeoutExpired, RuntimeError, ValueError) as exc:
            print(exc, flush=True)
            return None

    summary = query("summary")
    tests = query("tests")
    identifier = case_identifier(tests) or CASE
    query("test-details", "--test-id", identifier)
    query("activities", "--test-id", identifier)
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
    return (devices == {device} and summary.get("passedTests") == 1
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
            args.append(ONLY)
        rc = run(args, report("xcodebuild.log"))
        # Persist xcodebuild status first, even if the result bundle is missing or corrupt.
        report("exit.txt").write_text(f"{rc}\n")
        print(name, "xcodebuild exit", rc, flush=True)
        valid = name == "build"
        if name == "build" and not rc and (scratch / "signals").exists():
            valid = verify_resources(scratch, report)
        if bundle.is_dir() and name != "build":
            try:
                valid = inspect(bundle, report, scratch, udid)
            except Exception as exc:
                print(name, "Could not parse xcresult", exc, flush=True)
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
    sys.exit(main(*map(Path, sys.argv[1:])))
