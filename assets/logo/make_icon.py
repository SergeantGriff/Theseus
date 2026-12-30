"""Draws assets/Theseus.ico and assets/shield.png from logo.py. Run it again only if the shield changes."""
import io
import os
import struct
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from logo import A64, big, fr  # noqa: E402

OUT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
items = []
for n in sorted(fr):
    im = fr[n]
    if n < 256:
        rows = im.tobytes("raw", "BGRA")
        rows = b"".join([rows[i * n * 4:(i + 1) * n * 4] for i in range(n)][::-1])
        alpha, stride, mask = im.getchannel("A").tobytes(), ((n + 31) // 32) * 4, b""
        for y in range(n - 1, -1, -1):
            line = bytearray(stride)
            for x in range(n):
                if alpha[y * n + x] == 0:
                    line[x // 8] |= 128 >> (x % 8)
            mask += bytes(line)
        data = struct.pack("<IiiHHIIiiII", 40, n, n * 2, 1, 32, 0, 0, 0, 0, 0, 0) + rows + mask
    else:
        b = io.BytesIO()
        im.save(b, "PNG")
        data = b.getvalue()
    items.append((n, data))
at, head, body = 6 + 16 * len(items), struct.pack("<HHH", 0, 1, len(items)), b""
for n, data in items:
    head += struct.pack("<BBBBHHII", n % 256, n % 256, 0, 0, 1, 32, len(data), at + len(body))
    body += data
with open(os.path.join(OUT, "Theseus.ico"), "wb") as f:
    f.write(head + body)
big(A64, 256).save(os.path.join(OUT, "shield.png"))
