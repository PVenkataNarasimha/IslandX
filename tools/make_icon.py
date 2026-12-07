"""Generates res/islandx.ico: a dark pill with a light rim and a green dot.

The rim keeps the icon visible on both dark and light taskbars.
Pure Python (no dependencies). Run: python tools/make_icon.py
"""

import math
import os
import struct
import zlib

SIZES = [16, 20, 24, 32, 40, 48, 64, 256]
SUPERSAMPLE = 4

FILL = (16, 16, 18)
RIM = (235, 235, 240)
DOT = (52, 214, 102)


def render(size):
    """Returns rows of (r, g, b, a) tuples, top row first."""
    s = size
    w, h = 0.94 * s, 0.50 * s
    cx, cy = s / 2, s / 2
    r = h / 2
    x0, x1 = cx - w / 2 + r, cx + w / 2 - r
    rim = max(1.0, s / 20)
    dot_c = (cx + w / 2 - r, cy)
    dot_r = 0.36 * r

    rows = []
    n = SUPERSAMPLE
    for py in range(s):
        row = []
        for px in range(s):
            acc = [0.0, 0.0, 0.0, 0.0]
            for sy in range(n):
                for sx in range(n):
                    x = px + (sx + 0.5) / n
                    y = py + (sy + 0.5) / n
                    # Distance to the capsule's center segment.
                    qx = min(max(x, x0), x1)
                    d = math.hypot(x - qx, y - cy) - r
                    if d > 0:
                        continue
                    if math.hypot(x - dot_c[0], y - dot_c[1]) <= dot_r:
                        col = DOT
                    elif d > -rim:
                        col = RIM
                    else:
                        col = FILL
                    acc[0] += col[0]
                    acc[1] += col[1]
                    acc[2] += col[2]
                    acc[3] += 1
            cov = acc[3] / (n * n)
            if acc[3]:
                rgb = tuple(int(round(c / acc[3])) for c in acc[:3])
            else:
                rgb = (0, 0, 0)
            row.append(rgb + (int(round(cov * 255)),))
        rows.append(row)
    return rows


def dib_entry(size, rows):
    header = struct.pack("<IiiHHIIiiII", 40, size, size * 2, 1, 32, 0, 0, 0,
                         0, 0, 0)
    pixels = bytearray()
    for row in reversed(rows):  # Bottom-up.
        for r, g, b, a in row:
            pixels += bytes((b, g, r, a))
    mask_stride = ((size + 31) // 32) * 4
    mask = bytes(mask_stride * size)  # Alpha channel does the masking.
    return header + bytes(pixels) + mask


def png_entry(size, rows):
    raw = bytearray()
    for row in rows:
        raw.append(0)
        for r, g, b, a in row:
            raw += bytes((r, g, b, a))

    def chunk(tag, data):
        c = struct.pack(">I", len(data)) + tag + data
        return c + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    ihdr = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) +
            chunk(b"IDAT", zlib.compress(bytes(raw), 9)) +
            chunk(b"IEND", b""))


def main():
    images = []
    for size in SIZES:
        rows = render(size)
        data = png_entry(size, rows) if size >= 256 else dib_entry(size, rows)
        images.append((size, data))

    out = struct.pack("<HHH", 0, 1, len(images))
    offset = 6 + 16 * len(images)
    for size, data in images:
        dim = 0 if size >= 256 else size
        out += struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(data),
                           offset)
        offset += len(data)
    for _, data in images:
        out += data

    path = os.path.join(os.path.dirname(__file__), "..", "res", "islandx.ico")
    with open(path, "wb") as f:
        f.write(out)
    print("wrote", os.path.normpath(path), len(out), "bytes")


if __name__ == "__main__":
    main()
