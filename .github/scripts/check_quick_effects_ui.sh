#!/usr/bin/env bash
# Run only the synthetic Now Playing fixture, once on each device family.
set -euo pipefail
mkdir -p reports
test_method="${1:-testQuickEffectsRotation}"
case "$test_method" in
  testQuickEffectsRotation|testDJFromNowPlaying) ;;
  *) echo "Unknown UI test"; exit 1;;
esac
xcrun simctl list devices available -j | python3 -c '
import json, sys
devices = json.load(sys.stdin)["devices"]
for family in ("iPhone", "iPad"):
    udid = next((d["udid"] for key, items in sorted(devices.items(), reverse=True)
                 if ".iOS-27" in key for d in items if d["name"].startswith(family)), None)
    if not udid:
        sys.exit("Missing iOS 27 simulator for " + family)
    print(udid)
' > reports/quick-effects-devices.txt

# The UI target is injected only for simulator tests. Leave the checkout intact.
project=MeloX.xcodeproj/project.pbxproj
scheme=MeloX.xcodeproj/xcshareddata/xcschemes/MeloX.xcscheme
scratch=$(mktemp -d)
cp "$project" "$scheme" "$scratch/"
trap 'cp "$scratch/project.pbxproj" "$project"; cp "$scratch/MeloX.xcscheme" "$scheme"' EXIT
python3 .github/scripts/prepare_ipad_ui_tests.py
xcodebuild test -project MeloX.xcodeproj -scheme MeloX \
  -destination "platform=iOS Simulator,id=$(head -1 reports/quick-effects-devices.txt)" \
  -destination "platform=iOS Simulator,id=$(tail -1 reports/quick-effects-devices.txt)" \
  -maximum-concurrent-test-simulator-destinations 1 -parallel-testing-enabled NO \
  -only-testing:MeloXTabletUITests/MeloXTabletUITests/"$test_method" \
  -resultBundlePath "$scratch/QuickEffects.xcresult" CODE_SIGNING_ALLOWED=NO
xcrun xcresulttool get test-results summary --path "$scratch/QuickEffects.xcresult" \
  | tee reports/quick-effects-summary.json
python3 - <<'PY'
import json
from pathlib import Path
summary = json.loads(Path("reports/quick-effects-summary.json").read_text())
devices = {item["device"]["deviceId"] for item in summary["devicesAndConfigurations"]}
expected = set(Path("reports/quick-effects-devices.txt").read_text().splitlines())
assert devices == expected and len(devices) == 2, devices
assert summary["passedTests"] == 2 and summary["failedTests"] == summary["skippedTests"] == 0, summary
PY
if [[ "$test_method" == testDJFromNowPlaying ]]; then
  # Export only the two synthetic orientations from this simulator test.
  # Never gather screenshots from a real device or account.
  if ! xcrun xcresulttool export attachments --path "$scratch/QuickEffects.xcresult" \
    --output-path "$scratch/dj-attachments"; then
    echo "Optional simulator screenshot export unavailable" >&2
    exit 0
  fi
  python3 - "$scratch/dj-attachments" <<'PY'
import json
from pathlib import Path
import shutil
import sys
root = Path(sys.argv[1])
manifest = root / "manifest.json"
if not manifest.exists():
    sys.exit(0)
metadata = json.loads(manifest.read_text())
if not isinstance(metadata, list):
    sys.exit(0)
for index, test in enumerate(metadata):
    for item in test.get("attachments", []):
        name = item.get("suggestedHumanReadableName") or ""
        for orientation in ("landscape", "portrait"):
            if "dj-manual-" + orientation in name and item.get("exportedFileName"):
                source = root / Path(item["exportedFileName"]).name
                shutil.copyfile(source, Path("reports") / f"dj-{index}-{orientation}{source.suffix}")
PY
fi
