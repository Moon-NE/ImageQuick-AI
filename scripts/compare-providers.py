"""Compare actual saved outputs on just the pixels an edit changed (development)."""
from pathlib import Path
from PIL import Image
import json
import numpy as np
import sys

directory=Path(sys.argv[1])
def rgba(path):
    with Image.open(path) as im:return np.asarray(im.convert("RGBA"),dtype=np.int16)
original=rgba(next(directory.glob("fixture.png.*.bak")))
report=[]
for operation in ("inpaint","background"):
    cpu=rgba(directory/("CPU-"+operation+".png"))
    for ep in ("CUDA","DirectML"):
        path=directory/(ep+"-"+operation+".png")
        if not path.exists():continue
        gpu=rgba(path)
        mask=np.any(cpu!=original,axis=2)|np.any(gpu!=original,axis=2)
        delta=np.abs(cpu[:,:,:3]-gpu[:,:,:3])[mask]
        assert np.array_equal(cpu[:,:,3],gpu[:,:,3])
        report.append(dict(operation=operation,provider=ep,changed_pixels=int(mask.sum()),
                           mean_rgb_difference=float(delta.mean()),p99=float(np.percentile(delta,99)),maximum=int(delta.max())))
(directory/"provider-pixels.json").write_text(json.dumps(report,indent=2),encoding="utf8")
print(json.dumps(report))

