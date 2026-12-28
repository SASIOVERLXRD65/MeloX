"""Time three original YAMNet v1 patches on one LiteRT CPU thread, on synthetic audio."""
import hashlib
import resource
import statistics
import sys
import time
from pathlib import Path

import numpy as np
from ai_edge_litert.interpreter import Interpreter

if hashlib.sha256(Path(sys.argv[1]).read_bytes()).hexdigest() != '141fba1cdaae842c816f28edc4937e8b4f0af4c8df21862ccc6b52dc567993c3':
    raise ValueError("Unexpected weights")

model = Interpreter(model_path=sys.argv[1], num_threads=1)
t = np.arange(128000)/16000
samples = ((0.25+0.05*t)*np.sin(2*np.pi*440*t)+0.5*np.cos(2*np.pi*1234*t)).astype('f')/2
model.resize_tensor_input(0, [15600])
model.allocate_tensors()


def run():
    for i in [0, 7, 14]:
        model.set_tensor(0, samples[i*7680:i*7680+15600])
        model.invoke()
        model.get_tensor(203)


run()
wall, cpu = [], []
for _ in range(20):
    start, process = time.perf_counter(), time.process_time()
    run()
    wall.append((time.perf_counter()-start)*1000)
    cpu.append((time.process_time()-process)*1000)
print('Three patches, median wall/CPU (ms), peak process RSS (OS units)',
      statistics.median(wall), statistics.median(cpu), resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
