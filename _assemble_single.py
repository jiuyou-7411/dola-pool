import hashlib
import struct
import sys

boot_path, zip_path, out_path = sys.argv[1], sys.argv[2], sys.argv[3]

with open(boot_path, "rb") as f:
    boot = f.read()

digest = hashlib.sha256()
total = 0
with open(zip_path, "rb") as src, open(out_path, "wb") as out:
    out.write(boot)
    while True:
        chunk = src.read(4 * 1024 * 1024)
        if not chunk:
            break
        digest.update(chunk)
        out.write(chunk)
        total += len(chunk)
    out.write(struct.pack("<Q", total))
    out.write(digest.digest())
    out.write(b"DOLAPAY1")

print("payload", total)
