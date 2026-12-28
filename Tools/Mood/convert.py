"""Deterministic, offline YAMNet v1 TFLite -> MeloX Core ML conversion.

See docs/audio/MOOD_MODEL.md for the upstream artifact and license.
Only the CNN consumes the 96x64 log-mel patches. No retraining or calibration.
"""
import hashlib
import sys
from pathlib import Path

import coremltools as ct
import numpy as np
import tflite as tf

SOURCE_SHA256 = '141fba1cdaae842c816f28edc4937e8b4f0af4c8df21862ccc6b52dc567993c3'
OUTPUTS = [132, 271, 272, 273, 274, 275, 276]
VERSION = 'yamnet-v1-141fba1c-melox-1'


def convert(raw):
    if hashlib.sha256(raw).hexdigest() != SOURCE_SHA256:
        raise ValueError('Expected the original Google YAMNet float TFLite v1 artifact')
    model = tf.Model.GetRootAsModel(raw, 0)
    graph = model.Subgraphs(0)

    def weights(index):
        tensor = graph.Tensors(index)
        data = model.Buffers(tensor.Buffer()).DataAsNumpy()
        return np.frombuffer(data, dtype='<f4').reshape(tensor.ShapeAsNumpy())

    array = ct.models.datatypes.Array
    builder = ct.models.neural_network.NeuralNetworkBuilder(
        [('logMel', array(1, 96, 64))], [('scores', array(7))], use_float_arraytype=True)
    source = 'logMel'
    for i in range(84, 111):
        op = graph.Operators(i)
        kind = model.OperatorCodes(op.OpcodeIndex()).BuiltinCode()
        depthwise = kind == tf.BuiltinOperator.DEPTHWISE_CONV_2D
        assert depthwise or kind == tf.BuiltinOperator.CONV_2D
        options = tf.DepthwiseConv2DOptions() if depthwise else tf.Conv2DOptions()
        table = op.BuiltinOptions()
        options.Init(table.Bytes, table.Pos)
        assert options.Padding() == tf.Padding.SAME
        assert options.FusedActivationFunction() == tf.ActivationFunctionType.RELU
        # TFLite uses [1,H,W,C] for depthwise, [O,H,W,I] otherwise.
        kernel = weights(op.Inputs(1)).transpose((1, 2, 0, 3) if depthwise else (1, 2, 3, 0))
        height, width, inputs, outputs = kernel.shape
        name = f'conv{i}'
        builder.add_convolution(
            name, int(inputs), int(outputs), int(height), int(width),
            options.StrideH(), options.StrideW(), 'same', int(outputs) if depthwise else 1,
            kernel, weights(op.Inputs(2)), True, input_name=source, output_name=name,
            same_padding_asymmetry_mode='BOTTOM_RIGHT_HEAVY')
        source = f'relu{i}'
        builder.add_activation(source, 'RELU', name, source)

    builder.add_pooling('average', 3, 2, 1, 1, 'AVERAGE', 'VALID', source, 'pooled', is_global=True)
    dense = graph.Operators(112)
    builder.add_inner_product('musicHead', weights(dense.Inputs(1))[OUTPUTS],
                              weights(dense.Inputs(2))[OUTPUTS], 1024, 7, True, 'pooled', 'logits')
    builder.add_activation('sigmoids', 'SIGMOID', 'logits', 'scores')
    metadata = builder.spec.description.metadata
    metadata.versionString = VERSION
    metadata.author = 'Google YAMNet / TensorFlow Authors, converted and reduced by MeloX'
    metadata.license = 'Apache-2.0 (see MeloXMood-LICENSE.txt)'
    metadata.shortDescription = 'YAMNet v1 music and music-mood scores, not calibrated probabilities'
    metadata.userDefined['sourceSHA256'] = SOURCE_SHA256
    metadata.userDefined['outputIndices'] = ','.join(map(str, OUTPUTS))
    return builder.spec.SerializeToString(deterministic=True)


if __name__ == '__main__':
    output = convert(Path(sys.argv[1]).read_bytes())
    Path(sys.argv[2]).write_bytes(output)
    print(hashlib.sha256(output).hexdigest(), len(output))
