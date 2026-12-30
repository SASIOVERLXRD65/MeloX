#!/usr/bin/env bash
# DJ runs both entry points on synthetic signals. Keep the older quick effects run independent.
set -euo pipefail
mkdir -p reports
test_method="${1:-testQuickEffectsRotation}"
case "$test_method" in
  testQuickEffectsRotation) ;;
  testDJFromMainTab|testDJFromNowPlaying) test_method=testDJFromMainTab ;;
  *) echo "Unknown UI test"; exit 1;;
esac
if [[ "$test_method" == testDJFromMainTab ]]; then
  xcrun simctl list devices available -j | python3 .github/scripts/run_dj_ui.py select reports
else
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
fi

# The UI target is injected only for simulator tests. Leave the checkout intact.
project=MeloX.xcodeproj/project.pbxproj
scheme=MeloX.xcodeproj/xcshareddata/xcschemes/MeloX.xcscheme
scratch=$(mktemp -d)
cp "$project" "$scheme" "$scratch/"
trap 'cp "$scratch/project.pbxproj" "$project"; cp "$scratch/MeloX.xcscheme" "$scheme"' EXIT
if [[ "$test_method" == testDJFromMainTab ]]; then
  mkdir "$scratch/signals"
  python3 Tests/DJ/make_signals.py "$scratch/signals"
  python3 .github/scripts/prepare_ipad_ui_tests.py "$scratch/signals"
  # The runner records results before propagating each real xcodebuild failure.
  result=0
  python3 .github/scripts/run_dj_ui.py "$scratch" reports || result=$?
  exit "$result"
fi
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
