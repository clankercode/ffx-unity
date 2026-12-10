#!/usr/bin/env bash
# B205 (fast-paths-verify): the native fast paths' verify census. One developer save per area (25 areas by
# default) boots headless with FFXU_FAST_VERIFY=1, plays some updates each, and every call the fast paths
# (Ch_CalcElement, updateBoundsFromSkeleton) take is compared byte for byte with the game's own function.
# Prints a Markdown table per area (calls, mismatches, fallbacks, the calc_element branches taken) and
# exits 1 on any mismatch. A save where the headless host stops (an unported import) is marked "stopped" and
# the census goes on with a new process. No player and no GPU: it runs the native test binary (tests/fast_paths_census.rs)
# through tools/native.sh, which takes the build lock.
#
#   tools/fast-paths-census.sh                       # the default list
#   tools/fast-paths-census.sh --saves 7:bsil,41:kino02 --updates 600
#   tools/fast-paths-census.sh --out DIR             # where census.tsv/.md/.log go (.scratch/fast-paths-census)
#
# A list item is SAVE[:AREA], or SAVEbFIELD[:AREA] to also fight battle FIELD there (formation 0).
set -euo pipefail
repo="$(cd -- "$(dirname -- "$0")/.." && pwd)"
saves="1:bjyt,3:cdsp,7b6:bsil,13:ptkl,17:klyt,22:lchb,32:mihn,41:kino,46:djyt,48:genk,50:guad,51:kami"
saves+=",54:mcfr,56:maca,57:mcyt,62:bika,66:azit,67:hiku,71:bvyt,76:stbv,82:nagi,90:mtgz,95:zkrn,97:dome,108:sins"
updates=300
out="$repo/.scratch/fast-paths-census"
while [[ $# -gt 0 ]]; do
    case "$1" in
        --saves) saves="$2"; shift 2 ;;
        --updates) updates="$2"; shift 2 ;;
        --out) out="$2"; shift 2 ;;
        -h|--help) sed -n '2,13p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
        *) printf 'fast-paths-census: unknown argument %s (see --help)\n' "$1" >&2; exit 2 ;;
    esac
done
[[ "$updates" =~ ^[0-9]+$ ]] || { echo "fast-paths-census: --updates must be a number" >&2; exit 2; }
mkdir -p "$out"
# absolute: the test binary runs in cargo's working directory, not this one
out="$(cd -- "$out" && pwd)"
tsv="$out/census.tsv"
log="$out/census.log"
rm -f -- "$tsv" "$log"
# The host boots once per process: when it stops on a save (an unported import, say), that row says
# "stopped" and a new run takes the saves after it.
status=0
stops=0
left="$saves"
while [[ -n "$left" ]]; do
    part="$out/part.tsv"
    rm -f -- "$part"
    run=0
    FFXU_FAST_CENSUS="$left" FFXU_FAST_CENSUS_UPDATES="$updates" FFXU_FAST_CENSUS_OUT="$part" \
        "$repo/tools/native.sh" test linux --test fast_paths_census -- --nocapture >>"$log" 2>&1 || run=$?
    if [[ ! -s "$part" ]]; then
        printf 'fast-paths-census: no rows (exit %s); see %s\n' "$run" "$log" >&2
        tail -20 "$log" >&2
        exit 1
    fi
    if [[ -s "$tsv" ]]; then tail -n +2 "$part" >>"$tsv"; else cat "$part" >>"$tsv"; fi
    done_n=$(( $(wc -l <"$part") - 1 ))
    [[ "$run" -eq 0 ]] || status=$run
    if [[ "$(tail -n 1 "$part" | cut -f4)" == stopped ]]; then
        stops=$((stops + 1))
        left="$(printf '%s' "$left" | tr ',' '\n' | tail -n +"$((done_n + 1))" | paste -sd, -)"
    else
        left=""
    fi
done
rm -f -- "$out/part.tsv"
# The Markdown table: one row per area, then the totals.
python3 -I - "$tsv" >"$out/census.md" <<'EOF' || status=1
import csv, sys
rows = list(csv.DictReader(open(sys.argv[1]), delimiter="\t"))
branches = ["parent", "given_world", "own_world", "pitch", "elements", "given", "angles", "quat",
            "skip_upload", "uploads", "restore_66", "id_206a"]
cols = ["save", "area", "map", "updates", "calc_checked", "calc_mismatches", "calc_fallbacks"] + branches \
    + ["bounds_checked", "bounds_mismatches"]
print("| " + " | ".join(cols) + " |")
print("|" + "---|" * len(cols))
total = {c: 0 for c in cols[4:]}
stopped = [r["save"] for r in rows if r.get("updates") == "stopped"]
for r in rows:
    print("| " + " | ".join(r.get(c, "") for c in cols) + " |")
    for c in total:
        total[c] += int(r.get(c) or 0)
print("| **total** | %d areas | | | " % len(rows) + " | ".join(str(total[c]) for c in cols[4:]) + " |")
bad = total["calc_mismatches"] + total["bounds_mismatches"]
print()
print("%d areas, %d calc_element calls, %d updateBoundsFromSkeleton calls, %d mismatches"
      % (len(rows), total["calc_checked"], total["bounds_checked"], bad))
if stopped:
    print("the host stopped (not a fast-path mismatch; see census.log) on saves " + ", ".join(stopped))
if bad > 0:
    sys.exit(3)
EOF
cat "$out/census.md"
if grep -q MISMATCH "$log"; then status=1; fi
if [[ "$status" -ne 0 ]]; then
    printf 'fast-paths-census: FAIL (exit %s); see %s\n' "$status" "$log" >&2
    grep -E 'MISMATCH|panicked|mismatches on saves' "$log" | head -20 >&2 || true
    exit 1
fi
printf 'fast-paths-census: PASS, 0 mismatches, %s host stop(s) (%s)\n' "$stops" "$out/census.md"
