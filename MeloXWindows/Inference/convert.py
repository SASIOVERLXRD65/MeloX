"""Offline Google YAMNet v1 -> MeloX seven scores. See docs/audio/MOOD_MODEL.md."""
from hashlib import sha256
from pathlib import Path
import sys

import numpy as np
import onnx
from onnx import helper as h, numpy_helper as nh
import onnxruntime as ort
import tflite as tf

SOURCE = '141fba1cdaae842c816f28edc4937e8b4f0af4c8df21862ccc6b52dc567993c3'
LABELS = [132, 271, 272, 273, 274, 275, 276]


def convert(raw):
    if sha256(raw).hexdigest() != SOURCE:
        raise ValueError('Unexpected YAMNet weights')
    model = tf.Model.GetRootAsModel(raw, 0)
    graph = model.Subgraphs(0)
    nodes, params = [], []

    def read(i):
        t = graph.Tensors(i)
        return np.frombuffer(model.Buffers(t.Buffer()).DataAsNumpy(),
                             dtype='<f4').reshape(t.ShapeAsNumpy())

    def param(name, array):
        params.append(nh.from_array(array, name))
        return name

    x = 'logMel'
    for i in range(84, 111):
        op = graph.Operators(i)
        depth = model.OperatorCodes(op.OpcodeIndex()).BuiltinCode() == tf.BuiltinOperator.DEPTHWISE_CONV_2D
        options = tf.DepthwiseConv2DOptions() if depth else tf.Conv2DOptions()
        table = op.BuiltinOptions()
        options.Init(table.Bytes, table.Pos)
        kernel = read(op.Inputs(1)).transpose((3, 0, 1, 2) if depth else (0, 3, 1, 2))
        name = f'conv{i}'
        nodes.append(h.make_node('Conv', [x, param(name+'W', kernel),
                                          param(name+'B', read(op.Inputs(2)))], [name],
                                 strides=[options.StrideH(), options.StrideW()],
                                 group=kernel.shape[0] if depth else 1, auto_pad='SAME_UPPER'))
        x = f'relu{i}'
        nodes.append(h.make_node('Relu', [name], [x]))
    dense = graph.Operators(112)
    w = param('headW', read(dense.Inputs(1))[LABELS].T)
    b = param('headB', read(dense.Inputs(2))[LABELS])
    nodes.extend([h.make_node('GlobalAveragePool', [x], ['avg']),
                  h.make_node('Flatten', ['avg'], ['features']),
                  h.make_node('Gemm', ['features', w, b], ['logits']),
                  h.make_node('Sigmoid', ['logits'], ['scores'])])
    net = h.make_graph(nodes, 'MeloXMoodNet',
                       [h.make_tensor_value_info('logMel', 1, [1, 1, 96, 64])],
                       [h.make_tensor_value_info('scores', 1, [1, 7])], params)
    result = h.make_model(net, opset_imports=[h.make_opsetid('', 17)], ir_version=9)
    h.set_model_props(result, {'version': 'yamnet-v1-141fba1c-melox-1',
                              'license': 'Apache-2.0 Google YAMNet / TensorFlow Authors, reduced by MeloX'})
    onnx.checker.check_model(result)
    return result.SerializeToString()


if __name__ == '__main__':
    source, patches, dest = map(Path, sys.argv[1:])
    data = convert(source.read_bytes())
    session = ort.InferenceSession(data, providers=['CPUExecutionProvider'])
    windows = np.fromfile(patches, dtype='<f4').reshape(3, 1, 96, 64)
    scores = np.vstack([session.run(None, {'logMel': w[None]})[0] for w in windows])
    expected = np.array([0.008615, 6.54e-7, 3.644e-5, 5.414e-5, 3.401e-6, 2.487e-13, 3.878e-7])
    if not (np.isfinite(scores).all() and (np.abs(scores[0]-expected) < np.maximum(2e-7, .04*expected)).all()):
        raise ValueError(scores)
    dest.write_bytes(data)
    print(sha256(data).hexdigest(), scores)
