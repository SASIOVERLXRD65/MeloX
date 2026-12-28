"""Offline development check with local, SHA-pinned public-domain recordings only.
From the repo root, run python3 Tools/Mood/evaluate.py path/to/recording.ogg [...]
Requirements and recording sources are in docs/audio/MOOD_MODEL.md.
"""
import hashlib
import json
import os
import resource
from pathlib import Path
import subprocess
import sys
import tempfile
import time

import numpy as np
from coremltools.proto import Model_pb2
from verify import evaluate

RECORDINGS = {
    'e65b1f3d47def05bd7ad57a29a161f868e3413289c43cb718cd53db0ee0ea301': ('Symphony-II', 7),
    '77c355a7bbc0dec05eca247740ce34afe8d4ff61a53d7ef3266f1fc485b24bbc': ('Symphony-IV', 7),
    '84af3b26bda78274b032cf13a06a82a456dc18dd0016fcbc6eb8fc77e0574aa8': ('Chopin', 7),
    '90ed6bbb9554a5d6ffc63f599704dc185209e4155eaef1d501554a468ee32095': ('Joplin', 4),
}


def build(root):
    src = Path('vendor/AudioStreaming/Sources').resolve()
    header = src / 'MeloDSP/include/MeloDSP.h'
    (root/'module.modulemap').write_text(f'module MeloDSP {{ header "{header}" export * }}')
    obj = root/'dsp.o'
    subprocess.run(['cc', '-O3', '-I', header.parent, '-c', src/'MeloDSP/MeloDSP.c', '-o', obj], check=True)
    subprocess.run(['swiftc', '-swift-version', '6', '-O', '-I', root,
                    *sorted((src/'AudioStreaming/Effects').glob('*.swift')),
                    'Tools/Mood/Evaluation.swift', obj, '-o', root/'eval'], check=True)


def measure(root, model, file):
    name, count = RECORDINGS[hashlib.sha256(file.read_bytes()).hexdigest()]
    pcm, patches, scores = root/'clip.f32', root/'mel.f32', root/'scores.json'
    for start in range(0, count*30, 30):
        print(name, start, flush=True)
        subprocess.run(['ffmpeg', '-v', 'error', '-y', '-i', file, '-ss', str(start), '-t', '8',
                        '-ar', '44100', '-ac', '2', '-f', 'f32le', pcm], check=True)
        run = [root/'eval', pcm, patches]
        subprocess.run(run, check=True)
        mel = np.fromfile(patches, dtype='<f4').reshape(3, 96, 64)
        wall, cpu = time.perf_counter(), time.process_time()
        rows = np.stack([evaluate(model, patch) for patch in mel])
        print('numpy_wall_ms', (time.perf_counter()-wall)*1000, 'cpu_ms', (time.process_time()-cpu)*1000, flush=True)
        scores.write_text(json.dumps(rows.tolist(), allow_nan=False))
        subprocess.run([*run, scores], check=True)


if __name__ == '__main__':
    assert len(sys.argv) > 1 and sys.byteorder == 'little'
    os.environ.setdefault('MACOSX_DEPLOYMENT_TARGET', '15.0')
    data = Path('MeloXShared/Playback/MeloXMoodNet.mlmodel').read_bytes()
    net = Model_pb2.Model.FromString(data)
    with tempfile.TemporaryDirectory() as d:
        build(Path(d))
        for filename in sys.argv[1:]:
            measure(Path(d), net, Path(filename).resolve())
    print("Python evaluator peak RSS (OS units)", resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
    print("Maximum child process RSS incl. compiler (OS units)", resource.getrusage(resource.RUSAGE_CHILDREN).ru_maxrss)
