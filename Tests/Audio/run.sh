#!/bin/bash
set -eu
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
src=vendor/AudioStreaming/Sources
echo "module MeloDSP { header \"$PWD/$src/MeloDSP/include/MeloDSP.h\" export * }" > "$tmp/module.modulemap"
cc -std=c11 -Wall -Werror -O3 -I "$src/MeloDSP/include" -c "$src/MeloDSP/MeloDSP.c" -o "$tmp/dsp.o"
swiftc -swift-version 6 -O -I "$tmp" "$src"/AudioStreaming/Effects/*.swift Tests/Audio/main.swift "$tmp/dsp.o" -o "$tmp/check"
"$tmp/check"
