"""Validate serialized weights against Google LiteRT on generated non-music signals.

This independent NumPy interpreter checks the converted graph, not Apple's runtime.
"""
import sys
from pathlib import Path

import numpy as np
from ai_edge_litert.interpreter import Interpreter
from coremltools.proto import Model_pb2
from convert import OUTPUTS, convert


def evaluate(model, patch):
    value = patch[None, :, :]
    name = 'logMel'
    for layer in model.neuralNetwork.layers:
        assert list(layer.input) == [name]
        name = layer.output[0]
        kind = layer.WhichOneof('layer')
        if kind == 'convolution':
            c = layer.convolution
            assert c.HasField('same') and c.same.asymmetryMode == 0
            weight = np.array(c.weights.floatValue, 'f').reshape(
                c.outputChannels, c.kernelChannels, *c.kernelSize)
            height, width = c.kernelSize
            s, w = c.stride
            assert height == width and s == w and value.shape[1] % s == value.shape[2] % s == 0
            pad = max(0, height - s)
            sides = (pad // 2, pad - pad // 2)
            padded = np.pad(value, ((0, 0), sides, sides))
            tiles = np.lib.stride_tricks.sliding_window_view(
                padded, (height, width), axis=(1, 2))[:, ::s, ::s]
            if c.nGroups == 1:
                value = np.einsum('oihw,ixyhw->oxy', weight, tiles, optimize=True)
            else:
                assert c.nGroups == value.shape[0] == c.outputChannels
                value = np.einsum('ihw,ixyhw->ixy', weight[:, 0], tiles)
            value += np.array(c.bias.floatValue, 'f')[:, None, None]
        elif kind == 'activation' and layer.activation.HasField('ReLU'):
            value = np.maximum(value, 0)
        elif kind == 'pooling':
            assert layer.pooling.globalPooling and layer.pooling.type == layer.pooling.AVERAGE
            value = value.mean(axis=(1, 2))
        elif kind == 'innerProduct':
            dense = layer.innerProduct
            value = np.array(dense.weights.floatValue, 'f').reshape(7, 1024) @ value
            value += np.array(dense.bias.floatValue, 'f')
        elif kind == 'activation' and layer.activation.HasField('sigmoid'):
            value = 1 / (1 + np.exp(-value.astype(float)))
        else:
            raise ValueError(layer.name)
    assert name == 'scores'
    return value


def run():
    data = Path(sys.argv[2]).read_bytes()
    assert data == convert(Path(sys.argv[1]).read_bytes())
    model = Model_pb2.Model.FromString(data)
    runtime = Interpreter(model_path=sys.argv[1], num_threads=1)
    runtime.resize_tensor_input(0, [128000])
    runtime.allocate_tensors()
    t = np.arange(128000) / 16000
    left = ((0.25 + 0.05*t)*np.sin(2*np.pi*440*t)).astype('f')
    right = (0.5*np.cos(2*np.pi*1234*t)).astype('f')
    tests = {'two-tone': (left + right)/2, 'noise': np.random.default_rng(3).normal(0, 0.1, t.shape),
             'chirp': 0.4*np.sin(2*np.pi*(100*t+300*t*t)),
             'pulses': np.exp(-20*(t % 0.25))*np.sin(2*np.pi*170*t)}
    for name, pcm in tests.items():
        runtime.set_tensor(0, pcm.astype('f'))
        runtime.invoke()
        mel = runtime.get_tensor(142)
        ref = runtime.get_tensor(203)[[0, 7, 14]][:, OUTPUTS]
        got = np.stack([evaluate(model, mel[i*48:i*48+96]) for i in [0, 7, 14]])
        np.testing.assert_allclose(got, ref, rtol=1e-4, atol=2e-6)
        print(name, 'max absolute error:', abs(got-ref).max(), 'first scores:', ref[0])


if __name__ == '__main__':
    run()
