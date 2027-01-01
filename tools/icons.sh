#!/bin/sh
# Renders the icon set from the drawings in qportico-dist/src/icons: qportico.svg
# and qportico-light.svg, and for 16 pixels qportico-16.svg and
# qportico-light-16.svg, which keep the gate and the arrow apart. Needs icotool
# (icoutils) and Python 3 with Pillow,
# PyGObject and the SVG loader of librsvg; the build uses the committed outputs
# and needs none of them.
set -eu

root=$(cd "$(dirname "$0")/.." && pwd)
icons="$root/qportico-dist/src/icons"
png="$root/qportico-ui-avalonia/src/icons"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

python3 -I - "$icons" "$png" "$work" <<'PY'
import io
import struct
import sys

import gi

gi.require_version("GdkPixbuf", "2.0")
from gi.repository import GdkPixbuf
from PIL import Image

icons, png, work = sys.argv[1:]


def render(name, size):
    """Pixels only: no date and no tool name gets into a file."""
    drawing = f"{name}-16" if size == 16 else name
    pixels = GdkPixbuf.Pixbuf.new_from_file_at_size(f"{icons}/{drawing}.svg", size, size)
    image = Image.frombytes(
        "RGBA", (size, size), pixels.get_pixels(), "raw", "RGBA", pixels.get_rowstride()
    )
    # Some renderers leave out strokes without an error. The ring is one, and the only green.
    left = 2 if size == 16 else size * 53 // 256
    _, green, blue, _ = image.getpixel((left, size * 118 // 256))
    if green - blue < 60:
        sys.exit(f"icons.sh: {name} at {size} pixels has no ring")
    return image


for size in (16, 24, 32, 48, 64, 128, 256):
    for name in ("qportico", "qportico-light"):
        render(name, size).save(f"{png}/{name}-{size}.png", optimize=True)
for size in (16, 20, 24, 32, 40, 48, 64, 128, 256):
    render("qportico", size).save(f"{work}/{size:03}.png")
# No icp4, icp5 or icp6: macOS draws their PNG data as noise, and scales the
# others down for 16, 32 and 64 pixels.
entries = b""
for kind, size in (
    ("ic07", 128), ("ic08", 256), ("ic09", 512), ("ic10", 1024), ("ic11", 32),
    ("ic12", 64), ("ic13", 256), ("ic14", 512),
):
    data = io.BytesIO()
    render("qportico", size).save(data, "PNG", optimize=True)
    entries += struct.pack(">4sI", kind.encode(), 8 + data.tell()) + data.getvalue()
with open(f"{icons}/QPortico.icns", "wb") as file:
    file.write(struct.pack(">4sI", b"icns", 8 + len(entries)) + entries)
PY

mv "$work/256.png" "$work/large"
icotool -c -o "$icons/qportico.ico" "$work"/*.png --raw="$work/large"
