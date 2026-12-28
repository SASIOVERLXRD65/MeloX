#!/bin/bash
set -eu
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
src=vendor/AudioStreaming/Sources
echo "module MeloDSP { header \"$PWD/$src/MeloDSP/include/MeloDSP.h\" export * }" > "$tmp/module.modulemap"
cc -std=c11 -Wall -Werror -O3 -I "$src/MeloDSP/include" -c "$src/MeloDSP/MeloDSP.c" -o "$tmp/dsp.o"
model=MeloXShared/Playback/MeloXMoodNet.mlmodel
echo "69025cfc59ff73924126ef18859eef967ffd9cadb894384facad184956a04198  $model" | shasum -a 256 -c -
if [[ "$(uname)" == Darwin ]]; then
  export MACOSX_DEPLOYMENT_TARGET=15.0
  xcrun coremlcompiler compile "$model" "$tmp"
  test -d "$tmp/MeloXMoodNet.mlmodelc"
fi
swiftc -swift-version 6 -O -I "$tmp" "$src"/AudioStreaming/Effects/*.swift Tests/Audio/MoodChecks.swift Tests/Audio/main.swift "$tmp/dsp.o" -o "$tmp/check"
"$tmp/check" "$tmp/MeloXMoodNet.mlmodelc"
