#!/usr/bin/env bash
# Unit tests for tools/xboss-hold.sh (the x-boss ffx-multiplayer hold FIFO queue + release priority).
# Uses only temporary scratch dirs as $HOME and a temp queue file; never touches ~/.ffxu-mp-hold.* or the real queue.
set -euo pipefail

repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
helper=${FFXU_XBOSS_HOLD_HELPER:-$repo/tools/xboss-hold.sh}
# Each case sets HOME and the queue file; drop inherited overrides so no worker reaches the real lock, queue dir,
# queue file or a caller's priority.
unset FFXU_XBOSS_HOLD_LOCK FFXU_XBOSS_HOLD_QUEUE_DIR FFXU_MP_QUEUE_FILE FFXU_XBOSS_PRIORITY FFXU_XBOSS_NOTE

tmp=$(mktemp -d)
bg_pids=()
cleanup() {
    local p
    for p in "${bg_pids[@]}"; do
        if [[ $p =~ ^[1-9][0-9]*$ ]]; then
            kill "$p" 2>/dev/null || true
        fi
    done
    for p in "${bg_pids[@]}"; do
        if [[ $p =~ ^[1-9][0-9]*$ ]]; then
            wait "$p" 2>/dev/null || true
        fi
    done
    rm -rf -- "$tmp"
}
trap cleanup EXIT

wait_for_file() {
    local f=$1 tries=${2:-200}
    local i
    for ((i = 0; i < tries; i++)); do
        [[ -e $f ]] && return 0
        sleep 0.02
    done
    printf 'timed out waiting for %s\n' "$f" >&2
    return 1
}

wait_for_queued() {
    local qdir=$1 want=$2 err_file=$3 tries=${4:-200}
    local i count
    for ((i = 0; i < tries; i++)); do
        if [[ -d $qdir ]]; then
            count=$(find "$qdir" -maxdepth 1 -type f -name '[0-9]-*' 2>/dev/null | wc -l)
            (( count >= want )) && return 0
        elif [[ -n $err_file && -f $err_file ]] && grep -q 'ffx-multiplayer holds x-boss:' "$err_file" 2>/dev/null; then
            return 0
        fi
        sleep 0.02
    done
    printf 'timed out waiting for waiter #%s in %s\n' "$want" "$qdir" >&2
    return 1
}

# Small worker wrapper sourced against $helper in a fresh process (like a remote xleft.sh shell).
cat > "$tmp/worker.sh" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
helper=$1 priority=$2 note=$3 order_file=$4 started_flag=$5 release_flag=$6
# shellcheck disable=SC1090
. "$helper"
xboss_hold_acquire "$priority" "$note"
printf '%s\n' "$note" >> "$order_file"
if [[ -n $started_flag ]]; then : > "$started_flag"; fi
if [[ -n $release_flag ]]; then
    for _ in $(seq 1 300); do
        [[ -e $release_flag ]] && break
        sleep 0.02
    done
else
    sleep "${WORKER_HOLD_SECS:-0.15}"
fi
EOF
chmod +x "$tmp/worker.sh"

# --------------------------------------------------------------------------------
# Case 1: FIFO order A, B, C under HOLDS + waiting message names position & next
# --------------------------------------------------------------------------------
c1=$tmp/case1
mkdir -p "$c1/home"
mpq1=$c1/queue.md
printf '%s\n' '- 10:00 mp1 HOLDS 24 (test hold)' > "$mpq1"
order1=$c1/order.txt

# Initial holder holds fd 7 exclusively until we drop its gate file.
HOME=$c1/home FFXU_MP_QUEUE_FILE=$mpq1 FFXU_XBOSS_HOLD_POLL=0.05 \
    "$tmp/worker.sh" "$helper" normal holder-0 "$order1" "$c1/h0.started" "$c1/h0.release" \
    > "$c1/h0.out" 2> "$c1/h0.err" &
p_h0=$!; bg_pids+=("$p_h0")
wait_for_file "$c1/h0.started"

# Queue A, then B, then C. Give A a slower poll than B and B slower than C so plain polling fails deterministically.
HOME=$c1/home FFXU_MP_QUEUE_FILE=$mpq1 FFXU_XBOSS_HOLD_POLL=0.30 FFXU_XBOSS_HOLD_LOG_EVERY=1 \
    WORKER_HOLD_SECS=0.12 "$tmp/worker.sh" "$helper" normal lane-A "$order1" "" "" \
    > "$c1/a.out" 2> "$c1/a.err" &
p_a=$!; bg_pids+=("$p_a")
wait_for_queued "$c1/home/.ffxu-mp-hold.q" 1 "$c1/a.err"

HOME=$c1/home FFXU_MP_QUEUE_FILE=$mpq1 FFXU_XBOSS_HOLD_POLL=0.14 FFXU_XBOSS_HOLD_LOG_EVERY=1 \
    WORKER_HOLD_SECS=0.12 "$tmp/worker.sh" "$helper" normal lane-B "$order1" "" "" \
    > "$c1/b.out" 2> "$c1/b.err" &
p_b=$!; bg_pids+=("$p_b")
wait_for_queued "$c1/home/.ffxu-mp-hold.q" 2 "$c1/b.err"

HOME=$c1/home FFXU_MP_QUEUE_FILE=$mpq1 FFXU_XBOSS_HOLD_POLL=0.04 FFXU_XBOSS_HOLD_LOG_EVERY=1 \
    WORKER_HOLD_SECS=0.12 "$tmp/worker.sh" "$helper" normal lane-C "$order1" "" "" \
    > "$c1/c.out" 2> "$c1/c.err" &
p_c=$!; bg_pids+=("$p_c")
wait_for_queued "$c1/home/.ffxu-mp-hold.q" 3 "$c1/c.err"

# Wait until C has printed its waiting message before releasing holder-0.
for _ in $(seq 1 50); do
    grep -q 'you are 3rd in line' "$c1/c.err" 2>/dev/null && break
    sleep 0.02
done

: > "$c1/h0.release"
wait "$p_h0" "$p_a" "$p_b" "$p_c"

mapfile -t got1 < "$order1"
if [[ "${got1[*]}" != "holder-0 lane-A lane-B lane-C" ]]; then
    printf 'FAIL case 1 (FIFO order): got (%s), want (holder-0 lane-A lane-B lane-C)\n' "${got1[*]}" >&2
    exit 1
fi
grep -q 'ffx-multiplayer holds x-boss: one FFXU player at a time; you are 1st in line (next: lane-A; running: holder-0)' "$c1/a.err" || {
    printf 'FAIL case 1 (A wait msg):\n%s\n' "$(cat "$c1/a.err")" >&2; exit 1
}
grep -q 'ffx-multiplayer holds x-boss: one FFXU player at a time; you are 2nd in line (next: lane-A)' "$c1/b.err" || {
    printf 'FAIL case 1 (B wait msg):\n%s\n' "$(cat "$c1/b.err")" >&2; exit 1
}
grep -q 'ffx-multiplayer holds x-boss: one FFXU player at a time; you are 3rd in line (next: lane-A)' "$c1/c.err" || {
    printf 'FAIL case 1 (C wait msg):\n%s\n' "$(cat "$c1/c.err")" >&2; exit 1
}
left1=$(find "$c1/home/.ffxu-mp-hold.q" -maxdepth 1 -type f -name '[0-9]-*' | wc -l)
[[ $left1 == 0 ]] || { printf 'FAIL case 1: %s leftover ticket(s)\n' "$left1" >&2; exit 1; }
[[ ! -e $c1/home/.ffxu-mp-hold.q/.holder ]] || { printf 'FAIL case 1: leftover .holder file\n' >&2; exit 1; }

# --------------------------------------------------------------------------------
# Case 2: Release waiter arriving after two lane waiters goes first (and two releases stay FIFO)
# --------------------------------------------------------------------------------
c2=$tmp/case2
mkdir -p "$c2/home"
mpq2=$c2/queue.md
printf '%s\n' '- 10:00 mp1 HOLDS 24 (test hold)' > "$mpq2"
order2=$c2/order.txt

HOME=$c2/home FFXU_MP_QUEUE_FILE=$mpq2 FFXU_XBOSS_HOLD_POLL=0.05 \
    "$tmp/worker.sh" "$helper" normal holder-0 "$order2" "$c2/h0.started" "$c2/h0.release" \
    > "$c2/h0.out" 2> "$c2/h0.err" &
p_h0=$!; bg_pids+=("$p_h0")
wait_for_file "$c2/h0.started"

# Two lane waiters arrive first with fast polling.
HOME=$c2/home FFXU_MP_QUEUE_FILE=$mpq2 FFXU_XBOSS_HOLD_POLL=0.04 FFXU_XBOSS_HOLD_LOG_EVERY=1 \
    WORKER_HOLD_SECS=0.10 "$tmp/worker.sh" "$helper" normal lane-1 "$order2" "" "" \
    > "$c2/l1.out" 2> "$c2/l1.err" &
p_l1=$!; bg_pids+=("$p_l1")
wait_for_queued "$c2/home/.ffxu-mp-hold.q" 1 "$c2/l1.err"

HOME=$c2/home FFXU_MP_QUEUE_FILE=$mpq2 FFXU_XBOSS_HOLD_POLL=0.04 FFXU_XBOSS_HOLD_LOG_EVERY=1 \
    WORKER_HOLD_SECS=0.10 "$tmp/worker.sh" "$helper" normal lane-2 "$order2" "" "" \
    > "$c2/l2.out" 2> "$c2/l2.err" &
p_l2=$!; bg_pids+=("$p_l2")
wait_for_queued "$c2/home/.ffxu-mp-hold.q" 2 "$c2/l2.err"

# Release waiter R1 arrives after both lanes, with slower polling, then R2.
HOME=$c2/home FFXU_MP_QUEUE_FILE=$mpq2 FFXU_XBOSS_HOLD_POLL=0.25 FFXU_XBOSS_HOLD_LOG_EVERY=1 \
    WORKER_HOLD_SECS=0.10 "$tmp/worker.sh" "$helper" release release-165:walk "$order2" "" "" \
    > "$c2/r1.out" 2> "$c2/r1.err" &
p_r1=$!; bg_pids+=("$p_r1")
wait_for_queued "$c2/home/.ffxu-mp-hold.q" 3 "$c2/r1.err"

HOME=$c2/home FFXU_MP_QUEUE_FILE=$mpq2 FFXU_XBOSS_HOLD_POLL=0.06 FFXU_XBOSS_HOLD_LOG_EVERY=1 \
    WORKER_HOLD_SECS=0.10 "$tmp/worker.sh" "$helper" release release-165:menu-open "$order2" "" "" \
    > "$c2/r2.out" 2> "$c2/r2.err" &
p_r2=$!; bg_pids+=("$p_r2")
wait_for_queued "$c2/home/.ffxu-mp-hold.q" 4 "$c2/r2.err"

# Wait for lane-1 to see release-165:walk jump ahead to next.
for _ in $(seq 1 50); do
    grep -q 'you are 3rd in line (next: release-165:walk)' "$c2/l1.err" 2>/dev/null && break
    sleep 0.02
done

: > "$c2/h0.release"
wait "$p_h0" "$p_l1" "$p_l2" "$p_r1" "$p_r2"

mapfile -t got2 < "$order2"
if [[ "${got2[*]}" != "holder-0 release-165:walk release-165:menu-open lane-1 lane-2" ]]; then
    printf 'FAIL case 2 (release priority): got (%s), want (holder-0 release-165:walk release-165:menu-open lane-1 lane-2)\n' "${got2[*]}" >&2
    exit 1
fi
grep -q 'you are 3rd in line (next: release-165:walk)' "$c2/l1.err" || {
    printf 'FAIL case 2 (lane-1 wait msg did not update for release):\n%s\n' "$(cat "$c2/l1.err")" >&2; exit 1
}

# --------------------------------------------------------------------------------
# Case 3: Waiters killed while queued (SIGTERM trap + SIGKILL stale ticket) never block the next one
# --------------------------------------------------------------------------------
c3=$tmp/case3
mkdir -p "$c3/home"
mpq3=$c3/queue.md
printf '%s\n' '- 10:00 mp1 HOLDS 24 (test hold)' > "$mpq3"
order3=$c3/order.txt

HOME=$c3/home FFXU_MP_QUEUE_FILE=$mpq3 FFXU_XBOSS_HOLD_POLL=0.05 \
    "$tmp/worker.sh" "$helper" normal holder-0 "$order3" "$c3/h0.started" "$c3/h0.release" \
    > "$c3/h0.out" 2> "$c3/h0.err" &
p_h0=$!; bg_pids+=("$p_h0")
wait_for_file "$c3/h0.started"

# Waiter K1 will be SIGKILLed (leaves stale ticket, and we deliberately do not reap it until after K3 acquires).
HOME=$c3/home FFXU_MP_QUEUE_FILE=$mpq3 FFXU_XBOSS_HOLD_POLL=0.05 \
    "$tmp/worker.sh" "$helper" normal killed-sigkill "$order3" "" "" \
    > "$c3/k1.out" 2> "$c3/k1.err" &
p_k1=$!; bg_pids+=("$p_k1")
wait_for_queued "$c3/home/.ffxu-mp-hold.q" 1 "$c3/k1.err"

# Waiter K2 will be SIGTERMed (trap removes its ticket cleanly).
HOME=$c3/home FFXU_MP_QUEUE_FILE=$mpq3 FFXU_XBOSS_HOLD_POLL=5 \
    "$tmp/worker.sh" "$helper" normal killed-sigterm "$order3" "" "" \
    > "$c3/k2.out" 2> "$c3/k2.err" &
p_k2=$!; bg_pids+=("$p_k2")
wait_for_queued "$c3/home/.ffxu-mp-hold.q" 2 "$c3/k2.err"

# Waiter K3 stays alive and must get the lock promptly.
HOME=$c3/home FFXU_MP_QUEUE_FILE=$mpq3 FFXU_XBOSS_HOLD_POLL=0.05 \
    WORKER_HOLD_SECS=0.05 "$tmp/worker.sh" "$helper" normal survivor "$order3" "" "" \
    > "$c3/k3.out" 2> "$c3/k3.err" &
p_k3=$!; bg_pids+=("$p_k3")
wait_for_queued "$c3/home/.ffxu-mp-hold.q" 3 "$c3/k3.err"

# Kill K1 with SIGKILL (unreaped zombie test too!) and K2 with SIGTERM (trap test).
kill -KILL "$p_k1"
term_t0=$SECONDS
kill -TERM "$p_k2"
# K2's trap should exit quickly even though its poll interval is 5s.
wait "$p_k2" 2>/dev/null || true
if (( SECONDS - term_t0 > 2 )); then
    printf 'FAIL case 3: SIGTERM waiter took %ss to exit (trap did not interrupt sleep)\n' "$((SECONDS - term_t0))" >&2
    exit 1
fi

: > "$c3/h0.release"
wait "$p_h0" "$p_k3"
wait "$p_k1" 2>/dev/null || true

mapfile -t got3 < "$order3"
if [[ "${got3[*]}" != "holder-0 survivor" ]]; then
    printf 'FAIL case 3 (killed waiter): got (%s), want (holder-0 survivor)\n' "${got3[*]}" >&2
    exit 1
fi
left3=$(find "$c3/home/.ffxu-mp-hold.q" -maxdepth 1 -type f -name '[0-9]-*' | wc -l)
[[ $left3 == 0 ]] || { printf 'FAIL case 3: stale ticket not removed (%s left)\n' "$left3" >&2; exit 1; }

# --------------------------------------------------------------------------------
# Case 4: RELEASED ends the wait for everyone (fall back to shared lock, run concurrently)
# Also covers pre-HOLDS shared holder being waited for while HOLDS is active.
# --------------------------------------------------------------------------------
c4=$tmp/case4
mkdir -p "$c4/home"
mpq4=$c4/queue.md
printf '%s\n' '- 10:00 mp1 RELEASED 24 (no hold yet)' > "$mpq4"
order4=$c4/order.txt

# Pre-HOLDS player takes shared lock (no ticket).
HOME=$c4/home FFXU_MP_QUEUE_FILE=$mpq4 FFXU_XBOSS_HOLD_POLL=0.05 \
    "$tmp/worker.sh" "$helper" normal pre-hold "$order4" "$c4/pre.started" "$c4/pre.release" \
    > "$c4/pre.out" 2> "$c4/pre.err" &
p_pre=$!; bg_pids+=("$p_pre")
wait_for_file "$c4/pre.started"

# Now HOLDS starts while pre-hold is still running.
printf '%s\n' '- 10:05 mp2 HOLDS 24 (hold started)' >> "$mpq4"

# Two waiters arrive and must wait behind pre-hold (exclusive lock waits for shared holder).
HOME=$c4/home FFXU_MP_QUEUE_FILE=$mpq4 FFXU_XBOSS_HOLD_POLL=0.05 \
    "$tmp/worker.sh" "$helper" normal waiter-1 "$order4" "$c4/w1.started" "$c4/w1.release" \
    > "$c4/w1.out" 2> "$c4/w1.err" &
p_w1=$!; bg_pids+=("$p_w1")

HOME=$c4/home FFXU_MP_QUEUE_FILE=$mpq4 FFXU_XBOSS_HOLD_POLL=0.05 \
    "$tmp/worker.sh" "$helper" normal waiter-2 "$order4" "$c4/w2.started" "$c4/w2.release" \
    > "$c4/w2.out" 2> "$c4/w2.err" &
p_w2=$!; bg_pids+=("$p_w2")
wait_for_queued "$c4/home/.ffxu-mp-hold.q" 2 "$c4/w2.err"
sleep 0.15

if [[ -e $c4/w1.started || -e $c4/w2.started ]]; then
    printf 'FAIL case 4: waiter started while pre-HOLDS player still held shared lock\n' >&2
    exit 1
fi

# Now RELEASED arrives while pre-hold is STILL running! Both waiters must fall back to flock -s 7 and start at once.
printf '%s\n' '- 10:10 mp2 RELEASED 24 (hold ended)' >> "$mpq4"
wait_for_file "$c4/w1.started"
wait_for_file "$c4/w2.started"

# All three (pre-hold, waiter-1, waiter-2) are now holding the shared lock concurrently.
: > "$c4/pre.release"
: > "$c4/w1.release"
: > "$c4/w2.release"
wait "$p_pre" "$p_w1" "$p_w2"

left4=$(find "$c4/home/.ffxu-mp-hold.q" -maxdepth 1 -type f -name '[0-9]-*' | wc -l)
[[ $left4 == 0 ]] || { printf 'FAIL case 4: %s leftover ticket(s) after RELEASED\n' "$left4" >&2; exit 1; }

# --------------------------------------------------------------------------------
# Case 5: No HOLDS -> no ticket is taken, shared lock is used (concurrent runs)
# --------------------------------------------------------------------------------
c5=$tmp/case5
mkdir -p "$c5/home"
mpq5=$c5/queue.md
printf '%s\n' '- 10:00 mp1 RELEASED 24 (free)' > "$mpq5"
order5=$c5/order.txt

HOME=$c5/home FFXU_MP_QUEUE_FILE=$mpq5 FFXU_XBOSS_HOLD_POLL=0.05 \
    "$tmp/worker.sh" "$helper" normal shared-1 "$order5" "$c5/s1.started" "$c5/s1.release" \
    > "$c5/s1.out" 2> "$c5/s1.err" &
p_s1=$!; bg_pids+=("$p_s1")
wait_for_file "$c5/s1.started"

HOME=$c5/home FFXU_MP_QUEUE_FILE=$mpq5 FFXU_XBOSS_HOLD_POLL=0.05 \
    "$tmp/worker.sh" "$helper" release shared-2 "$order5" "$c5/s2.started" "$c5/s2.release" \
    > "$c5/s2.out" 2> "$c5/s2.err" &
p_s2=$!; bg_pids+=("$p_s2")
wait_for_file "$c5/s2.started"

# Both are running concurrently on shared lock; queue dir must not even exist.
if [[ -e $c5/home/.ffxu-mp-hold.q ]]; then
    printf 'FAIL case 5: queue dir created when no HOLDS is active\n' >&2
    exit 1
fi
: > "$c5/s1.release"
: > "$c5/s2.release"
wait "$p_s1" "$p_s2"

printf 'xboss hold queue test: PASS (5 cases)\n'
