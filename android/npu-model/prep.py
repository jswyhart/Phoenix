# YAMNet with its input fixed at ten seconds (160000 samples), only the class scores as output, shapes folded.
import collections, onnx, onnxruntime as ort
from onnx import shape_inference

m = onnx.load('../model/yamnet.onnx')
dim = m.graph.input[0].type.tensor_type.shape.dim[0]
dim.ClearField('dim_param'); dim.dim_value = 160000
keep = [o for o in m.graph.output if o.name == 'output_0']
del m.graph.output[:]; m.graph.output.extend(keep)
onnx.save(m, 'fixed.onnx')

so = ort.SessionOptions()
so.graph_optimization_level = ort.GraphOptimizationLevel.ORT_ENABLE_BASIC
so.optimized_model_filepath = 'static.onnx'
ort.InferenceSession('fixed.onnx', so, providers=['CPUExecutionProvider'])

m = shape_inference.infer_shapes(onnx.load('static.onnx'))
onnx.save(m, 'static.onnx')
print(collections.Counter(n.op_type for n in m.graph.node))
shapes = {v.name: [d.dim_value for d in v.type.tensor_type.shape.dim] for v in list(m.graph.value_info) + list(m.graph.output) + list(m.graph.input)}
for i, n in enumerate(m.graph.node):
    print(i, n.op_type, n.name[-50:], '->', n.output[0][-40:], shapes.get(n.output[0]))
    if n.op_type == 'Conv' and i > 0 and sum(1 for k in m.graph.node[:i] if k.op_type == 'Conv') >= 1: break
print('...');
for n in m.graph.node[-8:]: print(n.op_type, n.name[-50:], shapes.get(n.output[0]))
