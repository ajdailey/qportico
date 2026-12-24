#!/bin/sh
# Renders the icon set from qportico-dist/src/icons/qportico.svg and
# qportico-light.svg. Needs ImageMagick 6 (convert) and Python 3 with Pillow;
# the build uses the committed outputs and needs neither.
set -eu

root=$(cd "$(dirname "$0")/.." && pwd)
icons="$root/qportico-dist/src/icons"
png="$root/qportico-ui-avalonia/src/icons"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

render() {
    # -strip and the excluded chunks keep dates and tool names out of the PNG.
    convert -background none -density 384 "$1" -resize "$2x$2" -strip \
        -define png:exclude-chunks=date,time,tEXt,zTXt,iTXt "PNG32:$3"
}

for size in 16 24 32 48 64 128 256; do
    render "$icons/qportico.svg" "$size" "$png/qportico-$size.png"
    render "$icons/qportico-light.svg" "$size" "$png/qportico-light-$size.png"
done

convert "$png/qportico-16.png" "$png/qportico-24.png" "$png/qportico-32.png" \
    "$png/qportico-48.png" "$png/qportico-64.png" "$png/qportico-128.png" \
    "$png/qportico-256.png" "$icons/qportico.ico"

render "$icons/qportico.svg" 1024 "$work/qportico-1024.png"
python3 -I - "$work/qportico-1024.png" "$icons/QPortico.icns" <<'PY'
import sys
from PIL import Image
Image.open(sys.argv[1]).save(sys.argv[2], format="ICNS")
PY
