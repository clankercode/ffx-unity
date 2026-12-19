#!/usr/bin/env bash
# B560: frames from a FrameClip dir -> a 60 fps mp4 (flipped when the csv says rows run from the bottom) plus a crop of
# the indicator's corner at 2x, so the cactuar can be seen at real size and close up.
# Usage: encode-clip.sh CLIPDIR OUTBASE
set -uo pipefail
dir=$1 base=$2
head1=$(head -1 "$dir/frames.csv")
vf="format=yuv420p"
[[ $head1 == *"rows from the top: False"* ]] && vf="vflip,$vf"
ffmpeg -loglevel error -y -framerate 60 -i "$dir/%04d.jpg" -vf "$vf" -c:v libx264 -crf 18 -pix_fmt yuv420p \
    "$base.mp4" || { echo "ENCODE FAIL"; exit 1; }
# the indicator sits in the bottom-right corner: a 480x270 crop scaled 2x (nearest, so pixels stay honest)
ffmpeg -loglevel error -y -framerate 60 -i "$dir/%04d.jpg" \
    -vf "${vf%,format=yuv420p},crop=480:270:iw-480:ih-270,scale=960:540:flags=neighbor,format=yuv420p" \
    -c:v libx264 -crf 16 -pix_fmt yuv420p "$base-corner2x.mp4" || { echo "CROP FAIL"; exit 1; }
echo "flip=$([[ $vf == vflip* ]] && echo yes || echo no) $(ls "$dir"/*.jpg | wc -l) frames -> $base.mp4 + $base-corner2x.mp4"
