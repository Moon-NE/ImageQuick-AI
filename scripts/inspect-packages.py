"""Verify the byte content and sizes of both portable distribution archives."""
import argparse
import hashlib
import json
from pathlib import Path
from zipfile import ZipFile

root=Path(__file__).resolve().parents[1]
parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument("output",type=Path)
parser.add_argument("expanded",type=Path,nargs="?")
parser.add_argument("--artifacts",type=Path,default=root/"artifacts")
parser.add_argument("--portable-only",action="store_true")
args=parser.parse_args()
if not __debug__:raise RuntimeError("Package verification requires Python assertions")
art=args.artifacts
expanded=args.expanded or art/"ImageQuickAI"
output=args.output
output.parent.mkdir(parents=True,exist_ok=True)
def digest(f):
    return hashlib.file_digest(f,"sha256").hexdigest()

def inspect(filename,base,prefix):
    path=art/filename
    groups={}
    seen=set()
    with ZipFile(path) as z:
        for e in z.infolist():
            if e.is_dir():continue
            name=e.filename.replace("\\","/")
            assert name.startswith(prefix) and ".." not in Path(name).parts,name
            relative=name[len(prefix):]
            assert relative not in seen,relative
            seen.add(relative)
            assert "onnxruntime_profile__" not in relative
            local=base/relative
            assert local.stat().st_size==e.file_size,relative
            with local.open("rb") as f,z.open(e) as packed:assert digest(f)==digest(packed),relative
            group="runtime_and_codecs"
            if relative.startswith("models/"):group="models"
            elif relative.startswith("providers/"):group=relative.split("/")[1]+"_provider"
            elif relative.startswith("licenses/") or relative.endswith((".md",".cmd")) or relative=="models.json":group="docs_and_licenses"
            elif relative.startswith("ImageQuickAI."):group="app"
            groups[group]=groups.get(group,0)+e.file_size
    with path.open("rb") as f:h=digest(f)
    return {"archive_bytes":path.stat().st_size,"unpacked_bytes":sum(groups.values()),"sha256":h,"file_count":len(seen),"groups_bytes":groups},seen

base,files=inspect("ImageQuickAI-win-x64.zip",expanded,"ImageQuickAI/")
assert not any(n.startswith("providers/cuda/") for n in files)
assert {"ImageQuickAI.exe","ImageQuickAI.dll","ImageQuickAI.runtimeconfig.json","ImageQuickAI.deps.json","providers/directml/onnxruntime.dll","libsharpyuv.dll","libwebp.dll","providers/cpu/onnxruntime.dll","providers/directml/DirectML.dll","models/inpainting/lama.onnx","models/segmentation/u2netp.onnx"}<=files
def portable_file(path):
    name=path.name.lower()
    return not (path.as_posix().lower().startswith(("licenses/cuda/","providers/cuda/","hardware-checks/"))
                or name=="settings.json" or name.endswith((".bak",".tmp",".partial"))
                or (name.startswith("onnxruntime_profile__") and name.endswith(".json")))
expected={p.relative_to(expanded).as_posix() for p in expanded.rglob("*")
          if p.is_file() and portable_file(p.relative_to(expanded))}
assert expected==files,(expected-files,files-expected)
report={"main":base,"combined_payload_bytes":base["unpacked_bytes"],"verification":"All archive entries passed ZIP CRC during read and equal their local payload files by SHA-256."}
if not args.portable_only:
    cuda,extension=inspect("ImageQuickAI-CUDA12-win-x64.zip",root/"assets/cuda","")
    assert "providers/cuda/onnxruntime_providers_cuda.dll" in extension
    report["cuda"]=cuda
    report["combined_payload_bytes"]+=cuda["unpacked_bytes"]
output.write_text(json.dumps(report,indent=2),encoding="utf8")
print(json.dumps(report,indent=2))

