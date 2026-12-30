#!/usr/bin/env bash
# Run only on disposable simulators. Never open a real device or an account.
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$root"
mkdir -p build
reports="$(mktemp -d "$root/build/player-ui-XXXXXXXX")"
echo "UI evidence: $reports"
scratch="$(mktemp -d)"
project=MeloX.xcodeproj/project.pbxproj
scheme=MeloX.xcodeproj/xcshareddata/xcschemes/MeloX.xcscheme
cp "$project" "$scheme" "$scratch/"
trap 'cp "$scratch/project.pbxproj" "$project"; cp "$scratch/MeloX.xcscheme" "$scheme"' EXIT

xcrun simctl list devices available -j | python3 -c '
import json, sys
from pathlib import Path
inventory = json.load(sys.stdin)["devices"]
devices = [item for runtime, items in inventory.items() if runtime.endswith(".iOS-27-2")
           for item in items if item.get("isAvailable", True)]
for family, preferred in (("iPhone", "iPhone 17"), ("iPad", "iPad Pro 13-inch (M5)")):
    pool = [d for d in devices if d["name"].startswith(family) and "Duo" not in d["name"]]
    if not pool:
        sys.exit("Missing " + family + " simulator for iOS 27.2")
    device = next((d for d in pool if d["name"] == preferred), pool[0])
    print(device["name"], device["udid"])
    (Path(sys.argv[1]) / (family + ".txt")).write_text(device["udid"])
' "$reports"
mkdir "$scratch/signals"
python3 Tests/DJ/make_signals.py "$scratch/signals"
python3 .github/scripts/prepare_ipad_ui_tests.py "$scratch/signals"
options=(-project MeloX.xcodeproj -scheme MeloX -configuration Debug
    -derivedDataPath "$scratch/Derived" -parallel-testing-enabled NO
    CODE_SIGNING_ALLOWED=NO CODE_SIGNING_REQUIRED=NO)
xcodebuild build-for-testing "${options[@]}" \
  -destination "platform=iOS Simulator,id=$(cat "$reports/iPhone.txt")" \
  2>&1 | tee "$reports/build.log"
app="$scratch/Derived/Build/Products/Debug-iphonesimulator/MeloX.app"
for signal in "$scratch"/signals/*.wav; do cmp "$signal" "$app/$(basename "$signal")"; done
[[ "$(/usr/libexec/PlistBuddy -c 'Print :CFBundleIdentifier' "$app/Info.plist")" == Lxrd.Sonora ]]

failed=0
for family in iPhone iPad; do
    id="$(cat "$reports/$family.txt")"
    result="$scratch/$family.xcresult"
    out="$reports/$family"
    mkdir "$out"
    xcodebuild test-without-building "${options[@]}" -destination "platform=iOS Simulator,id=$id" \
      -only-testing:MeloXTabletUITests/MeloXTabletUITests/testSonoraAlbumFromNowPlaying \
      -only-testing:MeloXTabletUITests/MeloXTabletUITests/testSonoraHomePlaylistAndPlayback \
      -only-testing:MeloXTabletUITests/MeloXTabletUITests/testSonoraRemoveUpcomingTrack \
      -only-testing:MeloXTabletUITests/MeloXTabletUITests/testQuickEffectsRotation \
      -resultBundlePath "$result" 2>&1 | tee "$out/test.log" || failed=1
    if [[ ! -d "$result" ]]; then failed=1; continue; fi
    xcrun xcresulttool get test-results summary --path "$result" > "$out/summary.json" || failed=1
    xcrun xcresulttool get test-results tests --path "$result" > "$out/tests.json" || failed=1
    xcrun xcresulttool export attachments --path "$result" --output-path "$out/screenshots" || failed=1
    python3 .github/scripts/check_sonora_results.py "$out" "$id" || failed=1
done
exit "$failed"
