"""Development-only inspection for the pinned Carve graph."""
import sys
import onnx
from onnx import shape_inference
model=onnx.load(sys.argv[1])
model=shape_inference.infer_shapes(model,data_prop=True)
graph=model.graph
shapes={v.name:[d.dim_value or d.dim_param for d in v.type.tensor_type.shape.dim] for v in list(graph.value_info)+list(graph.input)}
shapes.update({i.name:list(i.dims) for i in graph.initializer})
seen=set()
for node in graph.node:
    if node.op_type=="MatMul":
        pair=tuple(str(shapes.get(s)) for s in node.input)
        if pair not in seen:
            seen.add(pair)
            print(node.name, pair, shapes.get(node.output[0]))
        if len(seen)>45: break

