"""Draws assets/Theseus.ico, the red one for when something needs attention, and assets/shield.png from logo.py. Run it again only if the shield changes."""
import colorsys
import io
import os
import struct
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from logo import A64, big, fr  # noqa: E402

OUT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def red(im):
    """The same shield, with everything gold in red."""
    im = im.convert("RGBA").copy()
    px = im.load()
    for y in range(im.height):
        for x in range(im.width):
            r, g, b, a = px[x, y]
            h, s, v = colorsys.rgb_to_hsv(r / 255, g / 255, b / 255)
            if a and s > .35 and .05 < h < .2:
                r, g, b = (round(c * 255) for c in colorsys.hsv_to_rgb(.01, min(1, s * .95), v * .95))
                px[x, y] = (r, g, b, a)
    return im


def icon(name, change):
    items = []
    for n in sorted(fr):
        im = change(fr[n])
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
    with open(os.path.join(OUT, name), "wb") as f:
        f.write(head + body)


icon("Theseus.ico", lambda im: im)
icon("Theseus-red.ico", red)
big(A64, 256).save(os.path.join(OUT, "shield.png"))
