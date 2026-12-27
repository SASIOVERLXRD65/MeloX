#!/usr/bin/env bash
set -euo pipefail
export MACOSX_DEPLOYMENT_TARGET=15.0
out=$(mktemp -d)
trap 'rm -rf "$out"' EXIT

failed=0
run_check() {
    local name=$1
    shift
    echo "Checking $name"
    if ! swiftc -swift-version 5 -parse-as-library "$@" -o "$out/$name" || ! "$out/$name"; then
        echo "::error::Failed $name"
        failed=1
    fi
}

python3 -m unittest discover -v -s .github/scripts || failed=1
python3 -m unittest discover -v -s Tools/Tests || failed=1
run_check navigation -D DEBUG MeloXLocalization/*.swift MeloXWatchShared/AppFeatureAvailability.swift \
    MeloXShared/Navigation/OrderedNavigationItems.swift \
    MeloX/Core/Settings/Application/{ContentFeaturePreferences,NavigationPreferences,NavigationTabLayout}.swift \
    Tests/Navigation/NavigationTabLayoutChecks.swift
run_check scrub MeloXShared/Playback/PlaybackScrub.swift Tests/Playback/TabletMiniPlayerScrubChecks.swift
run_check layout MeloX/Features/Player/NowPlaying/Tablet/NowPlayingTabletLayout.swift \
    MeloX/Features/MusicCollection/MusicCollectionDetailMetrics.swift \
    MeloX/Features/Explore/ExploreFeaturedMetrics.swift .github/scripts/ValidateTabletLayout.swift
run_check search MeloXDesktop/Core/Search/FavoriteSongSearch.swift Tests/Search/FavoriteSongSearchChecks.swift
run_check transport MeloX/Core/Networking/NeteaseDirectClient.swift Tests/Networking/WEAPITransportChecks.swift
run_check captured MeloX/Features/SongRecognition/{SongRecognitionSampleBuffer,SongRecognitionCapturedAudioBuffer}.swift \
    Tests/SongRecognition/CapturedAudioBufferChecks.swift
run_check system MeloXDesktop/Core/Settings/Recognition/{SongRecognitionAudioSource,SongRecognitionPreferences}.swift \
    MeloXDesktop/Features/SongRecognition/{SongRecognitionSampleBuffer,SongRecognitionSystemAudioCapture,SongRecognitionAudioRecorder}.swift \
    Tests/SongRecognition/SystemAudioChecks.swift
exit "$failed"
