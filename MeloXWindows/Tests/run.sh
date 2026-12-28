#!/bin/sh
set -eu
cd "$(dirname "$0")/../.."
src=vendor/AudioStreaming/Sources/MeloDSP
cc -std=c11 -Wall -Werror -O2 -I "$src/include" "$src/MeloDSP.c" MeloXWindows/Tests/dsp.c -lm -o MeloXWindows/Tests/dsp-check
MeloXWindows/Tests/dsp-check
c++ -std=c++20 -Wall -Werror -O2 MeloXWindows/Tests/mood.cpp -o MeloXWindows/Tests/mood-check
MeloXWindows/Tests/mood-check
