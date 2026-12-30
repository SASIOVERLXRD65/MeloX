"""Inspect the two outputs of build_ios_unsigned.sh after check_ipa_binaries.py."""

from hashlib import sha256
import json
from pathlib import Path
import plistlib
import re
import sys
from zipfile import ZipFile

BASE = "Payload/MeloX.app/"
WATCH = "Watch/MeloX Watch App.app/"
WIDGET = "PlugIns/MeloXLyricsWidget.appex/"
ROOT_ID = "Lxrd.Sonora"


def check(archive, revision, with_watch):
    if archive.testzip() is not None:
        raise ValueError("Invalid ZIP CRC")
    entries = archive.namelist()
    if len(set(entries)) != len(entries):
        raise ValueError("Duplicate ZIP members")
    fixture_names = {"01-Pulse-120.wav", "02-Pulse-125.wav", "03-Pulse-118.wav",
                     "04-NoGrid.wav", "Sonora-DJ-signals.zip"}
    if any(Path(n).name in fixture_names or ".xctest/" in n for n in entries):
        raise ValueError("Simulator-only fixtures in device package")
    if any(n.startswith(BASE + "Watch/") for n in entries) != with_watch:
        raise ValueError("Wrong Watch variant")
    if any("/_CodeSignature/" in n or n.endswith("embedded.mobileprovision") for n in entries):
        raise ValueError("Unexpected signature or provisioning data")
    notes = json.loads(archive.read(BASE + "ReleaseNotes.json"))
    if not re.fullmatch(r"[0-9a-f]{40}", revision) or notes["sourceRevision"] != revision:
        raise ValueError("Source revision mismatch")
    for model in ("BeatNetBDA", "MeloXMoodNet"):
        if not any(n.startswith(BASE + model + ".mlmodelc/") and archive.getinfo(n).file_size > 0
                   for n in entries):
            raise ValueError("Missing " + model)
    for license_file, text in [("Signalsmith-LICENSE.txt", b"Signalsmith Audio"),
                               ("MeloXMood-LICENSE.txt", b"Apache License")]:
        if text not in archive.read(BASE + license_file):
            raise ValueError("Missing license " + license_file)
    bundles = {"": ROOT_ID, WIDGET: ROOT_ID + ".LyricsWidget"}
    if with_watch:
        bundles[WATCH] = ROOT_ID + ".watchkitapp"
    for folder, expected in bundles.items():
        info = plistlib.loads(archive.read(BASE + folder + "Info.plist"))
        if info["CFBundleIdentifier"] != expected or not info["CFBundleDisplayName"].startswith("Sonora"):
            raise ValueError("Bundle identity mismatch for " + expected)
        if folder == WATCH and info["WKCompanionAppBundleIdentifier"] != ROOT_ID:
            raise ValueError("Incorrect companion")
        binary = BASE + folder + info["CFBundleExecutable"]
        if archive.getinfo(binary).file_size <= 4096:
            raise ValueError("Invalid executable for " + expected)
        if not folder:
            code = archive.read(binary)
            if not all(marker in code for marker in (b"now-playing-dj-console", b"ui.navigation.dj")):
                raise ValueError("Missing DJ entry point in application")
            main_digest = sha256(code).hexdigest()
        print(revision, expected, info["CFBundleShortVersionString"], info["CFBundleVersion"])
    return main_digest


if __name__ == "__main__":
    results = []
    for suffix in ("", "-no-watch"):
        path = Path("build") / f"MeloX-iOS{suffix}-unsigned.ipa"
        print(path)
        with ZipFile(path) as z:
            results.append(check(z, sys.argv[1], not suffix))
    if results[0] != results[1]:
        raise SystemExit("Application code differs between the two packages")
    print("Main binary SHA256", results[0])
