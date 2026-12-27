"""Check unsigned device payloads with Apple's binary inspection tools."""
import plistlib
import subprocess
import sys
import tempfile
from pathlib import Path


def inspect(executable, app):
    signature = subprocess.run(["codesign", "-dv", str(executable)], capture_output=True, text=True)
    if signature.returncode == 0 or "not signed at all" not in signature.stderr:
        raise RuntimeError(f"Expected unsigned binary: {executable}: {signature.stderr}")
    print("Unsigned:", executable.relative_to(app))
    dependencies = subprocess.check_output(["otool", "-L", str(executable)], text=True)
    print(dependencies)
    for line in dependencies.splitlines():
        if not line.startswith("\t"):
            continue
        dependency = line.strip().split(" (", 1)[0]
        if dependency.startswith(("/System/Library/", "/usr/lib/", "@rpath/libswift")):
            continue
        if dependency.startswith("@rpath/"):
            relative = dependency.removeprefix("@rpath/")
            if any((path / "Frameworks" / relative).is_file() for path in (app, executable.parent)):
                continue
        if dependency.startswith(("@executable_path/", "@loader_path/")):
            if (executable.parent / dependency.split("/", 1)[1]).is_file():
                continue
        raise RuntimeError(f"Unresolved dependency: {dependency}")


for package in sys.argv[1:]:
    with tempfile.TemporaryDirectory() as directory:
        subprocess.run(["ditto", "-x", "-k", package, directory], check=True)
        app = Path(directory) / "Payload/MeloX.app"
        for bundle in [app, *app.rglob("*.appex"), *app.rglob("*.app")]:
            info = plistlib.loads((bundle / "Info.plist").read_bytes())
            if (bundle / "embedded.mobileprovision").exists():
                raise RuntimeError(f"Unexpected provisioning profile in {bundle}")
            inspect(bundle / info["CFBundleExecutable"], app)
