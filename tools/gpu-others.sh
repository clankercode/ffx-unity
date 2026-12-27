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

# the box's CPU counters: "busy total" jiffies over every core (busy leaves out idle and iowait)
cpu_ticks() { awk '/^cpu / { t = 0; for (i = 2; i <= NF; i++) t += $i; print t - $5 - $6, t; exit }' /proc/stat; }

# one sample: "<others' %> <GPU busy %> <shader clock MHz> <top three, name:%,...> <box CPU busy %>"
# The CPU column is the whole box's (this run included): shared runs and browsers can starve the game thread while
# the GPU looks quiet (2026-12-04: load 23.6 on 16 cores, others 13% of the GPU, the game thread 4x slower).
sample() {
    local secs=$1 exe=${2:-} a b busy=0 n=0 i sclk c0 c1 cpu
    [[ -n $exe ]] && exe=$(readlink -f -- "$exe")
    c0=$(cpu_ticks)
    a=$(clients)
    for ((i = 0; i < secs * 4; i++)); do
        sleep 0.25
        busy=$((busy + $(cat "$dev/gpu_busy_percent" 2>/dev/null || echo 0))); n=$((n + 1))
    done
    b=$(clients)
    c1=$(cpu_ticks)
    cpu=$(awk -v a="$c0" -v b="$c1" 'BEGIN { split(a, x, " "); split(b, y, " "); d = y[2] - x[2]; v = 0
        if (d > 0) v = 100 * (y[1] - x[1]) / d; printf "%d", v }')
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
    done | sort -rn | awk -v busy=$((busy / (n ? n : 1))) -v sclk="${sclk:-?}" -v cpu="$cpu" '
        { tot += $1; if (NR <= 3) top = top (top ? "," : "") $2 ":" $1 }
        END { printf "%.1f %d %s %s %d\n", tot, busy, sclk, (top ? top : "-"), cpu }'
}

case ${1:-} in
    sample)
        shift
        read -r tot busy sclk top cpu < <(sample "$@")
        printf "others' graphics-engine time %s%% (%s); GPU busy %s%%; shader/memory clock %s MHz; box CPU busy %s%%\n" "$tot" "$top" "$busy" "$sclk" "$cpu" ;;
    quiet)
        shift; waited=0
        while :; do
            read -r tot busy sclk top cpu < <(sample 3)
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
        # field 6 (box CPU busy) is missing from samples written before 2026-12-04's CPU column
        awk '{ s += $2; if ($2 > m) { m = $2; at = $1 " " $5 } b += $3; n++
               if ($6 ~ /^[0-9]+$/) { cs += $6; cn++; if ($6 > cm) cm = $6 }
               split($4, c, "/"); if (c[1] ~ /^[0-9]+$/) { if (lo == "" || c[1] < lo) lo = c[1]; if (c[1] > hi) hi = c[1] }
               if (c[2] ~ /^[0-9]+$/) { if (mlo == "" || c[2] < mlo) mlo = c[2]; if (c[2] > mhi) mhi = c[2] } }
            END { if (n) printf "others %.1f%% on average, %.1f%% at most (%s), over %d samples; GPU busy %d%% on average; shader clock %s-%s MHz, memory clock %s-%s MHz%s\n",
                                  s / n, m, at, n, b / n, lo, hi, mlo, mhi,
                                  (cn ? sprintf("; box CPU busy %d%% on average, %d%% at most", cs / cn, cm) : "")
                  else print "no samples" }' "$2" ;;
    *) sed -n '2,/^set -/p' "$0" | sed '$d' | sed 's/^# \{0,1\}//' >&2; exit 2 ;;
esac
