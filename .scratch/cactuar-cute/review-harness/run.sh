#!/usr/bin/env bash
# B560 review: builds every cactuar look of two revisions outside Unity (stub UnityEngine maths, the SDK's compiler)
# and counts what the painter feeds its compositor and its bytes. Evidence for REVIEW.md; nothing here is game code.
# Usage: review-harness/run.sh [NEWREV [OLDREV]]   (default: HEAD and ffxu-dev)
set -uo pipefail
here=$(cd -- "$(dirname -- "$(readlink -f -- "${BASH_SOURCE[0]}")")" && pwd)
root=$(cd -- "$here/../../.." && pwd)
new=${1:-HEAD} old=${2:-ffxu-dev}
dotnet=${FFXU_REVIEW_DOTNET:-$(ls -d "$HOME"/.dotnet/dotnet 2>/dev/null | head -1)}
[[ -x $dotnet ]] || { echo "no dotnet: set FFXU_REVIEW_DOTNET" >&2; exit 2; }
sdk=$(ls -d "$HOME"/.dotnet/sdk/* | sort -V | tail -1)
ref=$(ls -d "$HOME"/.nuget/packages/microsoft.netcore.app.ref/*/ref/net* | sort -V | tail -1)
fw=$(basename "$ref")
work=$here/work; rm -rf -- "$work"; mkdir -p "$work" || { echo "MKDIR FAIL"; exit 1; }
git -C "$root" show "$new:unity/FFXUnity/Assets/FFXU/Runtime/UI/AutosaveCactuarSprite.cs" > "$work/new.orig.cs" \
    || { echo "SHOW FAIL $new"; exit 1; }
git -C "$root" show "$old:unity/FFXUnity/Assets/FFXU/Runtime/UI/AutosaveCactuarSprite.cs" > "$work/old.orig.cs" \
    || { echo "SHOW FAIL $old"; exit 1; }
python3 -I "$here/patch.py" "$work/new.orig.cs" "$work/new.cs" || { echo "PATCH FAIL"; exit 1; }
python3 -I "$here/patch.py" "$work/old.orig.cs" "$work/old.cs" || { echo "PATCH FAIL"; exit 1; }
refs=(); for d in "$ref"/*.dll; do refs+=("-r:$d"); done
printf '{ "runtimeOptions": { "tfm": "%s", "framework": { "name": "Microsoft.NETCore.App", "version": "%s" } } }\n' \
    "$fw" "$(basename "$(dirname "$(dirname "$ref")")")" > "$work/harness.runtimeconfig.json"
for v in new old; do
    cp -- "$work/harness.runtimeconfig.json" "$work/$v.runtimeconfig.json" || { echo "CP FAIL"; exit 1; }
    "$dotnet" "$sdk/Roslyn/bincore/csc.dll" -nologo -warn:0 -target:exe -out:"$work/$v.dll" "${refs[@]}" \
        "$here/Stubs.cs" "$here/Program.cs" "$work/$v.cs" > "$work/$v.csc.log" 2>&1 \
        || { echo "CSC FAIL $v"; cat "$work/$v.csc.log"; exit 1; }
    looks=4; [[ $v == old ]] && looks=3
    ( cd "$work" && nice -n 15 "$dotnet" "$work/$v.dll" "$work" "$looks" "$v" > "$here/$v.txt" ) \
        || { echo "RUN FAIL $v"; cat "$here/$v.txt"; exit 1; }
done
python3 -I "$here/analyse.py" "$work" > "$here/analysis.txt" || { echo "ANALYSE FAIL"; exit 1; }
rm -rf -- "$work"
echo "wrote $here/new.txt old.txt analysis.txt"
