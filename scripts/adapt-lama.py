"""Reproduce the batch-one layout adaptation for LaMa and its portable binary recipe."""
import argparse
import base64
import hashlib
import json
import struct
import zlib
import onnx
from onnx import helper, shape_inference, TensorProto

parser=argparse.ArgumentParser()
parser.add_argument("source")
parser.add_argument("output")
parser.add_argument("recipe")
args=parser.parse_args()
source=open(args.source,"rb").read()
assert hashlib.sha256(source).hexdigest()=="1faef5301d78db7dda502fe59966957ec4b79dd64e16f03ed96913c7a4eb68d6"
model=onnx.load_model_from_string(source)
shapes=shape_inference.infer_shapes(model,data_prop=True).graph.value_info
rank={v.name:len(v.type.tensor_type.shape.dim) for v in shapes}
nodes=[]
count=0
axis="imagequick_batch_axis"
model.graph.initializer.append(helper.make_tensor(axis,TensorProto.INT64,[1],[0]))
for node in model.graph.node:
    if node.op_type!="MatMul" or not any(rank.get(v)==5 for v in node.input):
        nodes.append(node)
        continue
    for i,v in enumerate(node.input):
        if rank.get(v)==5:
            name=node.name+"_4d_"+str(i)
            nodes.append(helper.make_node("Squeeze",[v,axis],[name],name=name))
            node.input[i]=name
        else:
            assert rank[v]==2
    original=node.output[0]
    node.output[0]=original+"_4d"
    nodes.append(node)
    nodes.append(helper.make_node("Unsqueeze",[node.output[0],axis],[original],name=node.name+"_batch"))
    count+=1
del model.graph.node[:]
model.graph.node.extend(nodes)
onnx.checker.check_model(model)
# All callers use one 512 x 512 image. Specializing the symbolic batch before
# offline constant folding removes thousands of shape calculations per run.
import onnxruntime as ort
from model_recipe import recipe
for value in [*model.graph.input,*model.graph.output]:
    value.type.tensor_type.shape.dim[0].dim_value=1
opts=ort.SessionOptions()
opts.intra_op_num_threads=4
opts.graph_optimization_level=ort.GraphOptimizationLevel.ORT_ENABLE_BASIC
opts.optimized_model_filepath=args.output
ort.InferenceSession(model.SerializeToString(),opts,providers=["CPUExecutionProvider"])
with open(args.output,"rb") as f:
    recipe(source,f.read(),args.recipe,count)