"""直接调用 FilmPick 生产版缩略图进程，保留可复验的合成样本。"""
import hashlib
import json
from pathlib import Path
import struct
import subprocess
import tempfile
import sys

root = Path("../artifacts").resolve()
exe = Path(sys.argv[1]).resolve(strict=True) if len(sys.argv) > 1 else root / "FilmPick-2.0.1-win-x64.exe"
out = Path(tempfile.mkdtemp(prefix="verify-", dir=root))
clip = out / "test.mp4"
subprocess.run(["ffmpeg", "-v", "error", "-f", "lavfi", "-i",
                "testsrc2=size=640x360:rate=24", "-t", "2", "-c:v", "libx265",
                "-x265-params", "log-level=error", "-pix_fmt", "yuv420p10le", str(clip)],
               check=True, timeout=60)
request = {"Original": str(clip), "Proxy": None}
result = subprocess.run([exe, "--thumbnail-worker"], input=(json.dumps(request) + chr(10)).encode(),
                        stdout=subprocess.PIPE, check=True, timeout=90)
w, h = struct.unpack_from("<ii", result.stdout)
pixels = result.stdout[8:]
assert (w, h) == (320, 180) and len(pixels) == w*h*4 and len(set(pixels[::4])) > 8
proof = dict(command="--thumbnail-worker", original=clip.name, width=w, height=h,
             frame=hashlib.sha256(pixels).hexdigest(), exe=hashlib.sha256(exe.read_bytes()).hexdigest())
report = out / "proof.json"
report.write_text(json.dumps(proof, indent=2), encoding="utf8")
print(report, proof)
