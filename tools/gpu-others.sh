#!/usr/bin/env bash
# What else is using the box's GPU, from the kernel's per-client counters (fdinfo `drm-engine-gfx`: the nanoseconds
# each DRM client has kept the graphics engine busy; overlapping jobs add up, so one client can pass 100%).
# tools/xleft.sh runs it on x-left around every GPU run. Normal GPU runs share the GPU lock (~/x-left-gpu.lock), so
# other players count here too; a benchmark (--exclusive) holds off the runs that take the lock, but not the desktop,
# browsers or other programs, and those can slow a frame-time measurement. Read a run's frame times next to its
# "GPU during the run" line.
#   gpu-others.sh sample SECONDS [EXE]       others' share over SECONDS (EXE: a program to leave out, e.g. the player)
#   gpu-others.sh quiet MAXWAIT PCT          wait (at most MAXWAIT s) until others use under PCT% for 3 s
#   gpu-others.sh watch SECONDS EXE OUT      append a sample to OUT every SECONDS until killed
#   gpu-others.sh summary OUT                the mean and maximum of OUT's samples, and the shader clock's range
# The clocks matter as much: under light load the Radeon's power management drops the shader clock (2100 to 800 MHz)
# and the memory clock (500 to 100 MHz, which slowed a pyrefly cost run's frames by about 1 ms), so a run's
# milliseconds are only comparable at the same clocks.
set -uo pipefail
dev=$(dirname -- "$(ls /sys/class/drm/card[0-9]*/device/gpu_busy_percent 2>/dev/null | head -n 1)")

# "pid client-id gfx-ns" for every DRM client on the box (several fds can share one client)
clients() {
    find /proc/[0-9]*/fd -lname '/dev/dri/*' 2>/dev/null | sed 's#/fd/#/fdinfo/#' |
        xargs -r awk 'FNR == 1 { split(FILENAME, p, "/"); pid = p[3]; id = "" }
            /^drm-client-id:/ { id = $2 }
            /^drm-engine-gfx:/ && id != "" { print pid, id, $2 }' 2>/dev/null | sort -k2,2 -u
}

# one sample: "<others' %> <GPU busy %> <shader clock MHz> <top three, name:%,...>"
sample() {
    local secs=$1 exe=${2:-} a b busy=0 n=0 i sclk
    [[ -n $exe ]] && exe=$(readlink -f -- "$exe")
    a=$(clients)
    for ((i = 0; i < secs * 4; i++)); do
        sleep 0.25
        busy=$((busy + $(cat "$dev/gpu_busy_percent" 2>/dev/null || echo 0))); n=$((n + 1))
    done
    b=$(clients)
    clk() { awk '/\*/ { v = $2; sub(/[Mm][Hh]z/, "", v); print v }' "$dev/$1" 2>/dev/null; }
    sclk="$(clk pp_dpm_sclk)/$(clk pp_dpm_mclk)"
    # only clients in both readings: one that opened the GPU during the sample has its lifetime counter in the
    # second, which once read as "others 570921.9%"
    awk -v secs="$secs" 'NR == FNR { t[$2] = $3; next }
        !($2 in t) { next }
        { d = $3 - t[$2]; if (d > 0) u[$1] += d }
        END { for (p in u) printf "%s %.1f\n", p, u[p] / (secs * 1e7) }' <(echo "$a") <(echo "$b") |
    while read -r pid pct; do
        [[ -n $exe && $(readlink "/proc/$pid/exe" 2>/dev/null) == "$exe" ]] && continue
        printf '%s %s\n' "$pct" "$(ps -o comm= -p "$pid" 2>/dev/null | tr ' ' _ || echo "$pid")"
    done | sort -rn | awk -v busy=$((busy / (n ? n : 1))) -v sclk="${sclk:-?}" '
        { tot += $1; if (NR <= 3) top = top (top ? "," : "") $2 ":" $1 }
        END { printf "%.1f %d %s %s\n", tot, busy, sclk, (top ? top : "-") }'
}

case ${1:-} in
    sample)
        shift
        read -r tot busy sclk top < <(sample "$@")
        printf "others' graphics-engine time %s%% (%s); GPU busy %s%%; shader/memory clock %s MHz\n" "$tot" "$top" "$busy" "$sclk" ;;
    quiet)
        shift; waited=0
        while :; do
            read -r tot busy sclk top < <(sample 3)
            if awk -v t="$tot" -v p="$2" 'BEGIN { exit !(t < p) }'; then
                printf "GPU quiet after %ss: others %s%% (%s)\n" "$waited" "$tot" "$top"; exit 0; fi
            waited=$((waited + 3))
            if (( waited >= $1 )); then
                printf "GPU still busy after %ss: others %s%% (%s); starting anyway\n" "$waited" "$tot" "$top"; exit 1; fi
        done ;;
    watch)
        shift
        while :; do printf '%s %s\n' "$(date +%T)" "$(sample "$1" "$2")" >> "$3"; done ;;
    summary)
        awk '{ s += $2; if ($2 > m) { m = $2; at = $1 " " $5 } b += $3; n++
               split($4, c, "/"); if (c[1] ~ /^[0-9]+$/) { if (lo == "" || c[1] < lo) lo = c[1]; if (c[1] > hi) hi = c[1] }
               if (c[2] ~ /^[0-9]+$/) { if (mlo == "" || c[2] < mlo) mlo = c[2]; if (c[2] > mhi) mhi = c[2] } }
            END { if (n) printf "others %.1f%% on average, %.1f%% at most (%s), over %d samples; GPU busy %d%% on average; shader clock %s-%s MHz, memory clock %s-%s MHz\n",
                                  s / n, m, at, n, b / n, lo, hi, mlo, mhi
                  else print "no samples" }' "$2" ;;
    *) sed -n '2,9p' "$0" >&2; exit 2 ;;
esac
