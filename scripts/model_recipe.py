"""Store a compact deterministic recipe that copies unchanged ONNX weight byte ranges."""
import base64
import hashlib
import json
import zlib

def fields(data, start, end):
    def integer(pos):
        result=shift=0
        while True:
            b=data[pos];pos+=1
            result|=(b&127)<<shift
            if not b&128:return result,pos
            shift+=7
    pos=start
    while pos<end:
        tag,pos=integer(pos)
        kind=tag&7
        if kind==2:
            n,pos=integer(pos)
            yield tag>>3,pos,pos+n
            pos+=n
        elif kind==0:_,pos=integer(pos)
        elif kind in (1,5):pos+=8 if kind==1 else 4
        else:raise ValueError("Unexpected protobuf wire type")

def tensors(data):
    graph=next((a,b) for n,a,b in fields(data,0,len(data)) if n==7)
    for n,a,b in fields(data,*graph):
        if n!=5:continue
        for tag,start,end in fields(data,a,b):
            if tag==9 and end-start>=1024:
                yield start,end,hashlib.sha256(memoryview(data)[start:end]).digest()

def recipe(source,target,path,count):
    original={key:(start,end-start) for start,end,key in tensors(source)}
    pos=0
    ops=[]
    def literal(a,b):
        if b>a:ops.append(base64.b64encode(zlib.compress(target[a:b],9)).decode())
    for a,b,key in tensors(target):
        if key in original:
            literal(pos,a);ops.append(original[key]);pos=b
    literal(pos,len(target))
    doc=dict(source=hashlib.sha256(source).hexdigest(),sha256=hashlib.sha256(target).hexdigest(),count=count,ops=ops)
    with open(path,"w") as f:json.dump(doc,f,separators=(",",":"))
    print("SHA-256",doc["sha256"],"copy/literal operations",len(ops))

