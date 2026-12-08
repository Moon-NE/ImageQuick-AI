"""Independent PNG text/CRC audit using only the Python standard library."""
import hashlib
import json
from pathlib import Path
import struct
import sys
import zlib

def metadata(path):
    data=path.read_bytes()
    assert data[:8]==b"\x89PNG\r\n\x1a\n"
    pos=8
    raw=[]
    decoded={}
    while pos<len(data):
        size,tag=struct.unpack_from(">I4s",data,pos)
        payload=data[pos+8:pos+8+size]
        crc,=struct.unpack_from(">I",data,pos+8+size)
        assert zlib.crc32(tag+payload)==crc,(str(path),tag)
        pos+=12+size
        if tag not in (b"tEXt",b"zTXt",b"iTXt"):continue
        key,rest=payload.split(b"\x00",1)
        if tag==b"zTXt":
            assert rest[0]==0
            rest=zlib.decompress(rest[1:])
        if tag==b"iTXt":
            packed,method=rest[:2]
            assert method==0
            _,_,rest=rest[2:].split(b"\x00",2)
            if packed:rest=zlib.decompress(rest)
        raw.append((tag.decode(),key.decode(),hashlib.sha256(payload).hexdigest()))
        decoded[key.decode()]=rest.decode("utf8")
    return raw,decoded

root=Path(sys.argv[1])
reference=next(root.glob("fixture.png.*.bak"))
chunks,values=metadata(reference)
assert json.loads(values["workflow"])["nodes"][0]["type"]=="KSampler"
assert json.loads(values["prompt"])["1"]["inputs"]["seed"]==123
assert "LoRA" in values["parameters"]
images=[root/"fixture.png",root/"16bit.png",*root.glob("crop*.png"),*root.glob("*-inpaint.png"),*root.glob("*-background.png"),*root.glob("edit-*.png")]
checked=[]
for path in images:
    assert metadata(path)==(chunks,values),str(path)
    checked.append(path.name)
report={"input":reference.name,"identical_chunk_bytes_and_decoded_text":checked,"original_chunks":chunks,"decoded_metadata":values}
(root/"png-metadata-audit.json").write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding="utf8")
print("PASS",len(checked),"saved PNGs,",len(chunks),"original text chunks each")

