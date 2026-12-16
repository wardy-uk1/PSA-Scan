#!/usr/bin/env python3
"""Build PSA Scan's icon files from branding/icon.svg and branding/icon-small.svg.

Run from the repo root after changing either SVG:  python3 tools/make-icons.py
Needs rsvg-convert (librsvg, e.g. `sudo apt install librsvg2-bin`) and Pillow.

Writes (all committed, so builds don't need these tools):
  src/PsaScan.App/Assets/psascan.ico   Windows .exe, window and installer icon (16-256 px)
  packaging/macos/PsaScan.icns         macOS app bundle icon (16-1024 px)
  packaging/linux/psascan.png          Linux menu icon (512 px)
  branding/psascan-256.png             README / GitHub picture

The simplified icon is used at 32 px and below, where the full one's pins and trace blur.
"""
import io
import os
import struct
import subprocess
import sys

from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
FULL = os.path.join(ROOT, "branding", "icon.svg")
SMALL = os.path.join(ROOT, "branding", "icon-small.svg")
SMALL_MAX = 32  # sizes up to this use the simplified icon


def render(svg: str, size: int) -> bytes:
    """Rasterise an SVG to a size x size PNG."""
    return subprocess.run(
        ["rsvg-convert", "-w", str(size), "-h", str(size), svg],
        check=True, capture_output=True,
    ).stdout


def icon_png(size: int) -> bytes:
    return render(SMALL if size <= SMALL_MAX else FULL, size)


def mac_png(size: int) -> bytes:
    """macOS icons sit inside a margin (the artwork is about 80% of the canvas)."""
    inner = round(size * 0.805)
    art = Image.open(io.BytesIO(icon_png(inner)))
    canvas = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    off = (size - inner) // 2
    canvas.paste(art, (off, off), art)
    out = io.BytesIO()
    canvas.save(out, "PNG")
    return out.getvalue()


def write_ico(path: str, sizes: list[int]) -> None:
    """ICO with one PNG image per size (supported since Windows Vista)."""
    images = [icon_png(s) for s in sizes]
    header = struct.pack("<HHH", 0, 1, len(images))
    offset = 6 + 16 * len(images)
    entries = b""
    for size, data in zip(sizes, images):
        dim = 0 if size >= 256 else size  # 0 means 256
        entries += struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(data), offset)
        offset += len(data)
    with open(path, "wb") as f:
        f.write(header + entries + b"".join(images))


def write_icns(path: str) -> None:
    """ICNS with PNG chunks; each type code is a fixed pixel size."""
    types = [("icp4", 16), ("icp5", 32), ("icp6", 64), ("ic07", 128), ("ic08", 256),
             ("ic09", 512), ("ic10", 1024), ("ic11", 32), ("ic12", 64), ("ic13", 256), ("ic14", 512)]
    body = b""
    for code, size in types:
        data = mac_png(size)
        body += code.encode("ascii") + struct.pack(">I", 8 + len(data)) + data
    with open(path, "wb") as f:
        f.write(b"icns" + struct.pack(">I", 8 + len(body)) + body)


def main() -> int:
    write_ico(os.path.join(ROOT, "src", "PsaScan.App", "Assets", "psascan.ico"),
              [16, 20, 24, 32, 40, 48, 64, 128, 256])
    write_icns(os.path.join(ROOT, "packaging", "macos", "PsaScan.icns"))
    with open(os.path.join(ROOT, "packaging", "linux", "psascan.png"), "wb") as f:
        f.write(icon_png(512))
    with open(os.path.join(ROOT, "branding", "psascan-256.png"), "wb") as f:
        f.write(icon_png(256))
    print("Icons written.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
