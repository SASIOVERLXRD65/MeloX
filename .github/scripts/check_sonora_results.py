"""Reject stale, wrong-device, skipped or partial simulator evidence."""
import json
from pathlib import Path
import sys

METHODS = (
    "testSonoraAlbumFromNowPlaying",
    "testSonoraHomePlaylistAndPlayback",
    "testSonoraRemoveUpcomingTrack",
    "testQuickEffectsRotation",
)
CAPTURES = ("album-portrait", "album-landscape", "playlist-portrait", "playlist-landscape",
            "home-portrait", "player-next", "equalizer", "effects")


def check(folder, udid):
    summary = json.loads((folder / "summary.json").read_text())
    devices = {item["device"]["deviceId"] for item in summary["devicesAndConfigurations"]}
    if (devices != {udid} or summary["passedTests"] != len(METHODS)
            or summary["failedTests"] or summary["skippedTests"]):
        raise ValueError(f"Unexpected results for {udid}: {summary}")
    tests = (folder / "tests.json").read_text()
    for method in METHODS:
        if method not in tests:
            raise ValueError(f"No result for {method}")
    screenshots = folder / "screenshots"
    manifest = json.loads((screenshots / "manifest.json").read_text())
    names = []
    for group in manifest:
        for attachment in group.get("attachments", []):
            path = screenshots / Path(attachment["exportedFileName"]).name
            if path.suffix.lower() in {".png", ".jpg", ".jpeg", ".heic"} and path.stat().st_size:
                names.append(attachment.get("suggestedHumanReadableName") or attachment.get("name", ""))
    for capture in CAPTURES:
        if not any(name.startswith("sonora-" + capture) for name in names):
            raise ValueError(f"Missing screenshot for {capture}")
    print(f"{folder.name} {udid}: {len(METHODS)} tests, {len(CAPTURES)} named captures verified")


if __name__ == "__main__":
    check(Path(sys.argv[1]), sys.argv[2])
