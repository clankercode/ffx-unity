#!/usr/bin/env bash
# Memory protection for the heavy jobs (docs/dev-tools.md, "Memory limits"). tools/unity.sh, tools/native.sh and
# tools/release.sh source it ($root is the checkout):
#
#   mem_wait LABEL           wait until the machine has FFXU_MIN_AVAIL_MB (default 8192) of MemAvailable, and until the
#                            job another script started last has had FFXU_MEM_STAGGER seconds (default 30) to take its
#                            memory: two slots that look at the same moment would both count the same free memory
#   mem_capped KIND CMD...   mem_wait, then CMD through tools/capped.sh in a scope of its own with a hard limit
#
# KIND and its limit:  unity-test   FFXU_UNITY_TEST_MEM_MAX    10G    unity-build   FFXU_UNITY_BUILD_MEM_MAX   12G
#                      native-test  FFXU_NATIVE_TEST_MEM_MAX   8G     native-build  FFXU_NATIVE_BUILD_MEM_MAX  10G
# `infinity` takes a limit away (the shared slice's 18 GB stays). FFXU_MEM_SWAP_MAX (1G) is the scope's swap; the slice
# allows none, so it only counts if the slice does. FFXU_MEM_HIGH is MemoryHigh, by default the same as the limit: with
# no swap to move pages to, a job between a lower MemoryHigh and its limit is not ended but slowed to a crawl (tried
# 2027-01-01: 940 MB over a 900 MB MemoryHigh took 31 s in place of under one; 2 GB never ended).
#
# At the limit the kernel ends the run's largest process (the editor, a test program) and nothing else
# (OOMPolicy=continue): Unity.Licensing.Client, which the first editor starts and every other editor uses, lives on.
# Such a run exits 137 whatever the command itself said, and the file that FFXU_MEM_OOM_FILE names is made: a run that
# the kernel cut into is no pass, however complete what it wrote looks.
# Without a systemd user session the command runs without the cap, and says so.

mem_available_mb() { awk '/^MemAvailable:/ { print int($2 / 1024); exit }' "${FFXU_MEMINFO:-/proc/meminfo}" 2>/dev/null; }

# One admission at a time on the machine: "OWNER TIME" of the last one. A script's own next step never waits for its
# own last one (FFXU_MEM_OWNER: the script and the tools it runs).
export FFXU_MEM_OWNER=${FFXU_MEM_OWNER:-$$}
_mem_admit() {   # <seconds>: 0 when this script may start now
    local last=${shared:-$root}/.scratch/mem-admit owner="" at=0 now fd ok=0
    mkdir -p -- "${last%/*}"
    exec {fd}>>"$last.lock"
    flock "$fd"
    now=$(date +%s)
    { read -r owner at < "$last"; } 2>/dev/null || true
    if [[ $owner == "$FFXU_MEM_OWNER" || ! $at =~ ^[0-9]+$ ]] || (( now - at >= $1 || now < at )); then
        printf '%s %s\n' "$FFXU_MEM_OWNER" "$now" > "$last"
    else
        ok=1
    fi
    exec {fd}>&-
    return "$ok"
}

mem_wait() {   # <label>
    local need=${FFXU_MIN_AVAIL_MB:-8192} poll=${FFXU_MEM_POLL:-5} stagger=${FFXU_MEM_STAGGER:-30} have waited=0 why
    [[ $need != 0 ]] || return 0
    [[ $need =~ ^[0-9]+$ ]] || { printf 'FFXU_MIN_AVAIL_MB: a whole number of MB (0 = no check); got %q\n' "$need" >&2; return 2; }
    while :; do
        have=$(mem_available_mb) || have=""
        [[ -n $have ]] || return 0   # no MemAvailable to read: nothing to judge by
        why="$have MB available, $need MB needed (FFXU_MIN_AVAIL_MB)"
        if (( have >= need )) && _mem_admit "$stagger"; then
            (( waited == 0 )) || printf 'memory: %s MB available after %ss: starting %s\n' "$have" "$waited" "$1" >&2
            return 0
        fi
        if (( waited % (poll * 6) == 0 )); then
            if (( have >= need )); then why="another job started less than ${stagger}s ago (FFXU_MEM_STAGGER)"; fi
            printf 'memory: waiting to start %s: %s, %ss so far\n' "$1" "$why" "$waited" >&2
        fi
        sleep "$poll"
        waited=$((waited + poll))
    done
}

# Whether this session can make a scope at all (no systemd, a container, no user bus). Asked once a script.
mem_scopes_work() {
    if [[ -z ${_mem_scopes:-} ]]; then
        if command -v systemd-run >/dev/null 2>&1 \
            && systemd-run --user --scope -q --collect --unit="ffxu-probe-$$-$RANDOM" true >/dev/null 2>&1; then
            _mem_scopes=1
        else
            _mem_scopes=0
            printf 'memory: systemd-run --user does not work here: running WITHOUT the CPU and memory caps\n' >&2
        fi
    fi
    [[ $_mem_scopes == 1 ]]
}

mem_capped() {   # <kind> <command...>
    local kind=$1 max high swap=${FFXU_MEM_SWAP_MAX:-1G} name value unit=ffxu-$1-$$-$RANDOM
    shift
    case $kind in
        unity-test) max=${FFXU_UNITY_TEST_MEM_MAX:-10G} ;;
        unity-build) max=${FFXU_UNITY_BUILD_MEM_MAX:-12G} ;;
        native-test) max=${FFXU_NATIVE_TEST_MEM_MAX:-8G} ;;
        native-build) max=${FFXU_NATIVE_BUILD_MEM_MAX:-10G} ;;
        *) printf 'mem_capped: unknown kind %s\n' "$kind" >&2; return 2 ;;
    esac
    high=${FFXU_MEM_HIGH:-$max}
    for name in max high swap; do
        value=${!name}
        [[ $value =~ ^([0-9]+[KMG]?|infinity)$ ]] \
            || { printf 'memory: the %s limit of %s must be like 8G, 900M or infinity; got %q\n' "$name" "$kind" "$value" >&2; return 2; }
    done
    mem_wait "$kind" || return $?
    if ! mem_scopes_work; then
        nice -n 15 "$@"
        return $?
    fi
    # The scope is made inside capped.sh's: a process is in one scope only, so a limit set outside would be left behind
    # when capped.sh makes its own. It needs a name of its own (systemd-run's is made from the PID, which is the same).
    "$root/tools/capped.sh" systemd-run --user --scope -q --collect --unit="$unit" --slice=ffxu.slice \
        -p "CPUQuota=${FFXU_CPU_QUOTA:-300%}" -p "MemoryHigh=$high" -p "MemoryMax=$max" -p "MemorySwapMax=$swap" \
        -p OOMPolicy=continue "$root/tools/mem-guard.sh" inside "$kind" "$max" "$unit" nice -n 15 "$@"
}

# Whether the kernel ended a process in the scope of one of these processes (only scopes that mem_capped made count).
mem_oom_killed() {   # <pid...>
    local pid group killed
    for pid in "$@"; do
        group=$(sed -n 's/^0:://p' "/proc/$pid/cgroup" 2>/dev/null || true)
        [[ ${group##*/} == ffxu-*.scope ]] || continue
        killed=$(awk '$1 == "oom_kill" { print $2 }' "/sys/fs/cgroup$group/memory.events" 2>/dev/null || true)
        if (( ${killed:-0} > 0 )); then return 0; fi
    done
    return 1
}

# Inside the scope: run the command, then say what it used and whether the limit ended any of it.
if [[ ${BASH_SOURCE[0]} == "$0" ]]; then
    set -euo pipefail
    [[ ${1:-} == inside && $# -ge 5 ]] || { sed -n '2,/^$/p' "$0" | sed 's/^# \{0,1\}//' >&2; exit 2; }
    kind=$2 max=$3 unit=$4 status=0
    shift 4
    "$@" || status=$?
    group=/sys/fs/cgroup$(sed -n 's/^0:://p' /proc/self/cgroup)
    # only this scope's own numbers: in any other group they are somebody else's
    [[ ${group##*/} == "$unit.scope" ]] || exit "$status"
    peak=$(cat "$group/memory.peak" 2>/dev/null || echo 0)
    killed=$(awk '$1 == "oom_kill" { print $2 }' "$group/memory.events" 2>/dev/null || true)
    printf 'memory: %s used %s MB at most (file cache included), limit %s\n' "$kind" "$((peak / 1048576))" "$max" >&2
    if (( ${killed:-0} > 0 )); then
        # `oom` counts this scope's own limit only; a kill without one came from above it
        own=$(awk '$1 == "oom" { print $2 }' "$group/memory.events" 2>/dev/null || true)
        if (( ${own:-0} > 0 )); then
            printf 'FAIL: %s reached its memory limit (%s) and the kernel ended %s of its processes; see "Memory limits" in docs/dev-tools.md\n' \
                "$kind" "$max" "$killed" >&2
        else
            printf 'FAIL: the kernel ended %s processes of %s, which was under its own memory limit (%s): all FFXU jobs together reached the 18 GB of ffxu.slice, or the machine ran out\n' \
                "$killed" "$kind" "$max" >&2
        fi
        status=137
        if [[ -n ${FFXU_MEM_OOM_FILE:-} ]]; then : > "$FFXU_MEM_OOM_FILE"; fi
    fi
    exit "$status"
fi
