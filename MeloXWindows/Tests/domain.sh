#!/bin/sh
set -eu
cd "$(dirname "$0")/.."
src=../vendor/AudioStreaming/Sources/MeloDSP
mkdir -p out
cc -std=c11 -shared -fPIC -O2 -I "$src/include" "$src/MeloDSP.c" -lm -o out/libMeloDSP.so
LD_LIBRARY_PATH="$PWD/out:${LD_LIBRARY_PATH:-}" dotnet run --project Tests/Domain
