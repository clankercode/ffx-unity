#!/usr/bin/env bash
# Re-render the FFXU icon (Prism tails, plain lettering) and copy it into the project.
# Needs python3 + numpy + Pillow, rsvg-convert, ImageMagick. Output goes to ./out (git-ignored scratch).
set -e
here="$(cd "$(dirname "$0")" && pwd)"
out="${1:-$here/out}"
mkdir -p "$out"
cp "$here"/*.py "$out"/
cd "$out"
export TMPDIR="$PWD" MAGICK_TEMPORARY_PATH="$PWD"
nice -n 15 python3 -I -B compose9.py prism   # writes sky.npz (seed 26061) if missing, opt-prism-1024.png, opt-prism-small-1024.png
for s in 512 256 128 64; do
  magick opt-prism-1024.png -colorspace RGB -filter Lanczos -resize ${s}x${s} -colorspace sRGB -strip PNG32:opt-prism-$s.png
done
for s in 48 32 16; do
  magick opt-prism-small-1024.png -colorspace RGB -filter Lanczos -resize ${s}x${s} -colorspace sRGB -strip PNG32:opt-prism-$s.png
done
echo "Copy opt-prism-1024.png -> Assets/FFXU/Branding/FFXUIcon.png and opt-prism-small-1024.png -> FFXUIconSmall.png"
