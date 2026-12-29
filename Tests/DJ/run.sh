#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
src="$PWD/vendor/AudioStreaming/Sources"
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
echo "module MeloDJ { header \"$src/MeloDJ/include/MeloDJ.h\" export * }" > "$tmp/module.modulemap"
cxxlib=-lstdc++
if [[ $(uname) == Darwin ]]; then cxxlib=-lc++; fi
clang++ -std=c++17 -O3 -Wall -Werror -I"$src/MeloDJ/include" -c "$src/MeloDJ/MeloDJ.cpp" -o "$tmp/dj.o"
swiftc -parse-as-library -O -swift-version 6 -I "$tmp" "$src"/AudioStreaming/DJ/*.swift \
  Tests/DJ/Checks.swift "$tmp/dj.o" "$cxxlib" -o "$tmp/checks"
"$tmp/checks"
