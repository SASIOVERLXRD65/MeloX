#!/bin/sh
set -eu
cd "$(dirname "$0")/../.."
src=vendor/AudioStreaming/Sources/MeloDSP
cc -std=c11 -Wall -Werror -O2 -I "$src/include" "$src/MeloDSP.c" MeloXWindows/Tests/dsp.c -lm -o MeloXWindows/Tests/dsp-check
MeloXWindows/Tests/dsp-check
