"""Inspect the two outputs of build_ios_unsigned.sh after check_ipa_binaries.py."""

from hashlib import sha256
import json
from pathlib import Path
import plistlib
import re
import sys
import struct
import zlib
from zipfile import ZipFile

BASE = "Payload/MeloX.app/"
WATCH = "Watch/MeloX Watch App.app/"
WIDGET = "PlugIns/MeloXLyricsWidget.appex/"
ROOT_ID = "Lxrd.Sonora"


def check_icon_png(data, name):
    """Check the compiled pixels, including Apple's CgBI-optimized PNGs."""
    if not data.startswith(b"\x89PNG\r\n\x1a\n"):
        raise ValueError("Not a PNG: " + name)
    offset, cgbi, chunks, header = 8, False, [], None
    while offset + 12 <= len(data):
        length = struct.unpack_from(">I", data, offset)[0]
        kind = data[offset + 4:offset + 8]
        end = offset + 12 + length
        if end > len(data):
            raise ValueError("Truncated icon PNG: " + name)
        part = data[offset + 8:offset + 8 + length]
        if kind == b"CgBI":
            cgbi = True
        elif kind == b"IHDR":
            header = struct.unpack(">IIBBBBB", part)
        elif kind == b"IDAT":
            chunks.append(part)
        elif kind == b"IEND":
            break
        offset = end
    if header is None:
        raise ValueError("Missing icon header: " + name)
    width, height, depth, color, compression, filtering, interlace = header
    if not (16 <= width == height <= 1024 and depth == 8 and color in (2, 6)
            and compression == filtering == interlace == 0):
        raise ValueError("Unsupported icon PNG format: " + name)
    channels = 4 if color == 6 else 3
    stride = width * channels
    raw = zlib.decompress(b"".join(chunks), -15 if cgbi else 15)
    if len(raw) != height * (stride + 1):
        raise ValueError("Invalid icon pixel size: " + name)
    prev = bytearray(stride)
    blue, red, count = 0, 0, 0
    for y in range(height):
        start = y * (stride + 1)
        filter_type = raw[start]
        row = bytearray(raw[start + 1:start + 1 + stride])
        for i in range(stride):
            a = row[i - channels] if i >= channels else 0
            b = prev[i]
            c = prev[i - channels] if i >= channels else 0
            predict = 0
            if filter_type == 1:
                predict = a
            elif filter_type == 2:
                predict = b
            elif filter_type == 3:
                predict = (a + b) // 2
            elif filter_type == 4:
                pa, pb, pc = abs(b - c), abs(a - c), abs(a + b - 2 * c)
                predict = a if pa <= pb and pa <= pc else b if pb <= pc else c
            elif filter_type != 0:
                raise ValueError("Unsupported icon filter: " + name)
            row[i] = (row[i] + predict) & 255
        prev = row
        for i in range(0, stride, channels):
            if channels == 4 and row[i + 3] < 128:
                continue
            r, g, b = row[i:i + 3]
            if cgbi:
                r, b = b, r
            count += 1
            blue += b > r + 12
            red += r > b + 25 and r > g + 25
    if not count or blue / count < 0.50 or red / count > 0.12:
        raise ValueError(f"Compiled primary icon is not Sonora blue: {name} "
                         f"(blue={blue/max(1,count):.1%}, red={red/max(1,count):.1%})")
    print(f"Compiled blue primary icon verified: {name}, {width}x{height}")


def check_primary_icons(archive, info):
    for key, suffix, size in (("CFBundleIcons", "", "60x60"),
                              ("CFBundleIcons~ipad", "~ipad", "76x76")):
        icon_files = info.get(key, {}).get("CFBundlePrimaryIcon", {}).get("CFBundleIconFiles", [])
        expected = [stem for stem in icon_files if size in stem]
        if not expected:
            raise ValueError("Missing primary icon declaration: " + key)
        for stem in expected:
            name = BASE + stem + "@2x" + suffix + ".png"
            check_icon_png(archive.read(name), name)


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
            check_primary_icons(archive, info)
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
