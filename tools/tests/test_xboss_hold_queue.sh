#!/usr/bin/env bash
# Unit tests for tools/xboss-hold.sh (the x-boss ffx-multiplayer hold FIFO queue + release priority).
# Uses only temporary scratch dirs as $HOME and a temp queue file; never touches ~/.ffxu-mp-hold.* or the real queue.
set -euo pipefail

repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
helper=${FFXU_XBOSS_HOLD_HELPER:-$repo/tools/xboss-hold.sh}
# Each case sets HOME and the queue file; drop inherited overrides so no worker reaches the real lock, queue dir,
# queue file or a caller's priority.
unset FFXU_XBOSS_HOLD_LOCK FFXU_XBOSS_HOLD_QUEUE_DIR FFXU_MP_QUEUE_FILE FFXU_XBOSS_PRIORITY FFXU_XBOSS_NOTE \
    FFXU_XBOSS_HOLD_DATA_DIR FFXU_XBOSS_HOLD_PLAYER_PID FFXU_XBOSS_TMC_STATE_DIR FFXU_XBOSS_HOLD_GRACE \
    FFXU_XBOSS_HOLD_MARGIN FFXU_XBOSS_HOLD_KILL_AFTER FFXU_XBOSS_HOLD_FLUSH_TIMEOUT \
    FFXU_XLEFT_HOST FFXU_XLEFT_DIR FFXU_XLEFT_GAME FFXU_LOG_SCAN
real_rsync=$(command -v rsync)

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

# --------------------------------------------------------------------------------
# Shared local stand-ins for xleft.sh end-to-end cases (ssh, rsync, hostname, tmc)
# --------------------------------------------------------------------------------
mkdir -p "$tmp/bin" "$tmp/repo/tools"
cp "$repo/tools/xleft.sh" "$repo/tools/xboss-hold.sh" "$repo/tools/gpu-others.sh" "$repo/tools/log-scan.py" "$tmp/repo/tools/"
chmod +x "$tmp/repo/tools/xleft.sh"

cat > "$tmp/bin/hostname" <<'EOF'
#!/usr/bin/env bash
printf 'x-boss\n'
EOF
chmod +x "$tmp/bin/hostname"

cat > "$tmp/bin/ssh" <<'EOF'
#!/usr/bin/env bash
while [[ ${1:-} == -* ]]; do
    case $1 in
        -o) shift 2 ;;
        *) shift ;;
    esac
done
shift # host
if [[ ${1:-} == bash && ${2:-} == -s ]]; then
    if [[ -n ${FAKE_SSH_RUNNER_PID_FILE:-} ]]; then
        printf '%s\n' "$$" > "$FAKE_SSH_RUNNER_PID_FILE"
    fi
    exec bash -c "exec $*"
fi
exec bash -c "$*"
EOF
chmod +x "$tmp/bin/ssh"

cat > "$tmp/bin/rsync" <<EOF
#!/usr/bin/env bash
args=()
for a in "\$@"; do
    case \$a in
        --rsync-path=*)
            cmd=\${a#--rsync-path=}
            cmd=\${cmd%% && rsync}
            eval "\$cmd" 2>/dev/null || true
            ;;
        x-boss:*)
            args+=("\${a#x-boss:}")
            ;;
        *)
            args+=("\$a")
            ;;
    esac
done
exec "$real_rsync" "\${args[@]}"
EOF
chmod +x "$tmp/bin/rsync"

setup_xleft_case() {
    local dir=$1
    mkdir -p "$dir/home/src/tm-ci-lease" "$dir/remote/player" "$dir/game"
    printf '#!/usr/bin/env bash\nexit 0\n' > "$dir/remote/player/FFXUnity.x86_64"
    chmod +x "$dir/remote/player/FFXUnity.x86_64"
    : > "$dir/game/FFX.exe"
    printf '%s\n' '- 10:00 mp1 HOLDS 24 (test hold)' > "$dir/queue.md"
}

wait_for_lock_free() {
    local lockf=$1 tries=${2:-100} i
    for ((i = 0; i < tries; i++)); do
        if flock -n "$lockf" true 2>/dev/null; then
            return 0
        fi
        sleep 0.05
    done
    return 1
}

# --------------------------------------------------------------------------------
# Case 6: Hold is released immediately after tmc exits while the runner lives on
# (stalled stdout pipe keeps the post-release replay alive; also checks fd 7 not
# inherited by tmc and non-zero tmc exit code preserved).
# --------------------------------------------------------------------------------
c6=$tmp/case6
setup_xleft_case "$c6"
cat > "$c6/home/src/tm-ci-lease/tmc" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
if [[ -e /proc/$$/fd/7 ]]; then
    printf 'FAIL: tmc inherited fd 7\n' >&2
    exit 99
fi
: > "$TMC_STARTED"
for _ in $(seq 1 200); do
    [[ -e $TMC_FINISH ]] && break
    sleep 0.02
done
# Emit 2 MB (exceeds Linux FIFO/folio pipe capacity) so a stalled stdout pipe reliably blocks the post-release replay.
python3 -I -c 'import sys; sys.stdout.write("A" * 2097152 + "\nEXITED with code 0\n")'
printf 'tmc stderr line\n' >&2
: > "$TMC_EXITED"
exit "${TMC_EXIT_CODE:-0}"
EOF
chmod +x "$c6/home/src/tm-ci-lease/tmc"

mkfifo "$c6/stalled.fifo"
# Hold the read end open without reading until we drop $c6/drain, so writes >64 KB block in pipe_write
# and keep the remote runner alive after tmc exits.
bash -c 'exec <"$1"; while [[ ! -e $2 ]]; do sleep 0.05; done; cat >/dev/null' _ "$c6/stalled.fifo" "$c6/drain" &
p_drain6=$!; bg_pids+=("$p_drain6")

PATH="$tmp/bin:$PATH" HOME="$c6/home" FFXU_MP_QUEUE_FILE="$c6/queue.md" \
    FFXU_XLEFT_DIR="$c6/remote" FFXU_XLEFT_GAME="$c6/game" FFXU_LOG_SCAN=off \
    FFXU_XBOSS_HOLD_POLL=0.05 FFXU_XBOSS_HOLD_MARGIN=10 FFXU_XBOSS_HOLD_FLUSH_TIMEOUT=4 \
    FAKE_SSH_RUNNER_PID_FILE="$c6/runner.pid" \
    TMC_STARTED="$c6/tmc.started" TMC_FINISH="$c6/tmc.finish" TMC_EXITED="$c6/tmc.exited" TMC_EXIT_CODE=7 \
    "$tmp/repo/tools/xleft.sh" --host x-boss run --headless --timeout 20 -- --smoke \
    >"$c6/stalled.fifo" 2>"$c6/xleft.err" &
p_c6=$!; bg_pids+=("$p_c6")

wait_for_file "$c6/tmc.started"
wait_for_file "$c6/runner.pid"
runner6=$(cat "$c6/runner.pid")

if flock -n "$c6/home/.ffxu-mp-hold.lock" true 2>/dev/null; then
    printf 'FAIL case 6: hold lock was not held while tmc was running\n' >&2
    exit 1
fi
[[ -f $c6/home/.ffxu-mp-hold.q/.holder ]] || { printf 'FAIL case 6: .holder missing while running\n' >&2; exit 1; }

# Let tmc exit; the post-release cat will block on the stalled pipe while runner6 stays alive.
: > "$c6/tmc.finish"
wait_for_file "$c6/tmc.exited"

if ! wait_for_lock_free "$c6/home/.ffxu-mp-hold.lock" 40; then
    printf 'FAIL case 6: hold lock still held after tmc exited while runner lived on\n' >&2
    exit 1
fi
if ! kill -0 "$runner6" 2>/dev/null; then
    printf 'FAIL case 6: expected runner pid %s to still be alive during stalled post-release flush\n' "$runner6" >&2
    exit 1
fi
[[ ! -e $c6/home/.ffxu-mp-hold.q/.holder ]] || { printf 'FAIL case 6: .holder still present after tmc exited\n' >&2; exit 1; }

# Drain the stalled FIFO and verify xleft.sh preserves tmc's non-zero exit code (7).
: > "$c6/drain"
rc6=0
wait "$p_c6" || rc6=$?
wait "$p_drain6" 2>/dev/null || true
if [[ $rc6 != 7 ]]; then
    printf 'FAIL case 6: expected xleft.sh exit 7, got %s (err: %s)\n' "$rc6" "$(cat "$c6/xleft.err")" >&2
    exit 1
fi
grep -q 'EXITED with code 0' "$c6/remote"/.scratch/*/runner.out || {
    printf 'FAIL case 6: runner.out missing tmc output\n' >&2; exit 1
}

# --------------------------------------------------------------------------------
# Case 7: Runner whose stdout/stderr pipe is dead (reader killed mid-run) does NOT keep the lock
# --------------------------------------------------------------------------------
c7=$tmp/case7
setup_xleft_case "$c7"
cat > "$c7/home/src/tm-ci-lease/tmc" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
: > "$TMC_STARTED"
for _ in $(seq 1 200); do
    [[ -e $TMC_FINISH ]] && break
    sleep 0.02
done
python3 -I -c 'import sys; sys.stdout.write("B" * 2097152 + "\ndone\n"); sys.stderr.write("E" * 65536 + "\n")'
: > "$TMC_EXITED"
exit 0
EOF
chmod +x "$c7/home/src/tm-ci-lease/tmc"

mkfifo "$c7/pipe.fifo"
# Start a reader process that will be SIGKILLed mid-run (dead pipe).
bash -c 'exec <"$1"; sleep 60' _ "$c7/pipe.fifo" &
p_reader7=$!; bg_pids+=("$p_reader7")

PATH="$tmp/bin:$PATH" HOME="$c7/home" FFXU_MP_QUEUE_FILE="$c7/queue.md" \
    FFXU_XLEFT_DIR="$c7/remote" FFXU_XLEFT_GAME="$c7/game" FFXU_LOG_SCAN=off \
    FFXU_XBOSS_HOLD_POLL=0.05 FFXU_XBOSS_HOLD_MARGIN=10 FFXU_XBOSS_HOLD_FLUSH_TIMEOUT=2 \
    FAKE_SSH_RUNNER_PID_FILE="$c7/runner.pid" \
    TMC_STARTED="$c7/tmc.started" TMC_FINISH="$c7/tmc.finish" TMC_EXITED="$c7/tmc.exited" \
    "$tmp/repo/tools/xleft.sh" --host x-boss run --headless --timeout 20 -- --smoke \
    >"$c7/pipe.fifo" 2>&1 &
p_c7=$!; bg_pids+=("$p_c7")

wait_for_file "$c7/tmc.started"
if flock -n "$c7/home/.ffxu-mp-hold.lock" true 2>/dev/null; then
    printf 'FAIL case 7: hold lock was not held while tmc was running\n' >&2
    exit 1
fi

# Kill the pipe reader mid-run, then let tmc finish writing >128 KB and exit.
kill -KILL "$p_reader7"
wait "$p_reader7" 2>/dev/null || true
: > "$c7/tmc.finish"
wait_for_file "$c7/tmc.exited"

if ! wait_for_lock_free "$c7/home/.ffxu-mp-hold.lock" 60; then
    printf 'FAIL case 7: hold lock stayed held after pipe reader died\n' >&2
    exit 1
fi
wait "$p_c7" 2>/dev/null || true
[[ ! -e $c7/home/.ffxu-mp-hold.q/.holder ]] || { printf 'FAIL case 7: leftover .holder after dead-pipe run\n' >&2; exit 1; }
grep -q 'done' "$c7/remote"/.scratch/*/runner.out || {
    printf 'FAIL case 7: runner.out did not preserve tmc output on disk\n' >&2; exit 1
}

# --------------------------------------------------------------------------------
# Case 8: Runner timeout (--timeout + margin) releases the hold and exits when tmc hangs
# --------------------------------------------------------------------------------
c8=$tmp/case8
setup_xleft_case "$c8"
cat > "$c8/home/src/tm-ci-lease/tmc" <<'EOF'
#!/usr/bin/env bash
printf '%s\n' "$$" > "$TMC_PID_FILE"
: > "$TMC_STARTED"
sleep 60
EOF
chmod +x "$c8/home/src/tm-ci-lease/tmc"

t0=$SECONDS
rc8=0
PATH="$tmp/bin:$PATH" HOME="$c8/home" FFXU_MP_QUEUE_FILE="$c8/queue.md" \
    FFXU_XLEFT_DIR="$c8/remote" FFXU_XLEFT_GAME="$c8/game" FFXU_LOG_SCAN=off \
    FFXU_XBOSS_HOLD_POLL=0.05 FFXU_XBOSS_HOLD_MARGIN=1 FFXU_XBOSS_HOLD_KILL_AFTER=1 FFXU_XBOSS_HOLD_FLUSH_TIMEOUT=2 \
    TMC_STARTED="$c8/tmc.started" TMC_PID_FILE="$c8/tmc.pid" \
    "$tmp/repo/tools/xleft.sh" --host x-boss run --headless --timeout 1 -- --hang \
    >"$c8/xleft.out" 2>"$c8/xleft.err" || rc8=$?
elapsed8=$((SECONDS - t0))

if [[ $rc8 != 124 && $rc8 != 137 ]]; then
    printf 'FAIL case 8: expected timeout exit 124/137, got %s (err: %s)\n' "$rc8" "$(cat "$c8/xleft.err")" >&2
    exit 1
fi
if (( elapsed8 > 8 )); then
    printf 'FAIL case 8: runner cap took too long (%ss)\n' "$elapsed8" >&2
    exit 1
fi
if ! flock -n "$c8/home/.ffxu-mp-hold.lock" true 2>/dev/null; then
    printf 'FAIL case 8: hold lock still held after runner timeout\n' >&2
    exit 1
fi
[[ ! -e $c8/home/.ffxu-mp-hold.q/.holder ]] || { printf 'FAIL case 8: leftover .holder after timeout\n' >&2; exit 1; }
tmc8_pid=$(cat "$c8/tmc.pid")
sleep 0.1
if kill -0 "$tmc8_pid" 2>/dev/null; then
    kill -KILL "$tmc8_pid" 2>/dev/null || true
    printf 'FAIL case 8: hanging tmc pid %s survived runner timeout\n' "$tmc8_pid" >&2
    exit 1
fi
grep -q 'x-boss runner cap (2s) reached' "$c8/xleft.err" || {
    printf 'FAIL case 8: timeout message missing in stderr:\n%s\n' "$(cat "$c8/xleft.err")" >&2; exit 1
}

# --------------------------------------------------------------------------------
# Case 9: Stuck holder / stuck ticket whose tmc instance or player PID exited past
# the grace period no longer counts and is skipped in xboss-hold.sh's scan.
# --------------------------------------------------------------------------------
c9=$tmp/case9
mkdir -p "$c9/home/.ffxu-mp-hold.q" "$c9/tmc-state"
mpq9=$c9/queue.md
printf '%s\n' '- 10:00 mp1 HOLDS 24 (test hold)' > "$mpq9"

# 9a: Live wrapper in .holder whose tmc state-40.json exited 10s ago.
sleep 30 &
p_wrap9=$!; bg_pids+=("$p_wrap9")
# shellcheck disable=SC1090
. "$helper"
_xboss_pid_info "$p_wrap9"
wrap9_start=$_xboss_proc_start
data9="$c9/run1/data"
cat > "$c9/home/.ffxu-mp-hold.q/.holder" <<EOF
$p_wrap9 $wrap9_start stuck-tmc-holder
acquired=$(($(date +%s) - 30))
data_dir=$data9
EOF
ended9=$(($(date +%s) - 10))
cat > "$c9/tmc-state/state-40.json" <<EOF
{"game":"ffxu","phase":"exited","exit_code":0,"ended_epoch":$ended9,"launched_epoch":$((ended9 - 20)),"argv":["/player","--data-dir=$data9"]}
EOF

# Within grace (30s): holder still counts.
FFXU_XBOSS_TMC_STATE_DIR="$c9/tmc-state" FFXU_XBOSS_HOLD_GRACE=30 _xboss_read_holder "$c9/home/.ffxu-mp-hold.q"
if [[ $_xboss_current_holder != "stuck-tmc-holder" || ! -f $c9/home/.ffxu-mp-hold.q/.holder ]]; then
    printf 'FAIL case 9a (within grace): got current=(%s) holder_exists=%s\n' "$_xboss_current_holder" "$(test -f "$c9/home/.ffxu-mp-hold.q/.holder" && echo yes || echo no)" >&2
    exit 1
fi

# Past grace (2s): holder is skipped and .holder removed even though wrapper PID is still alive.
FFXU_XBOSS_TMC_STATE_DIR="$c9/tmc-state" FFXU_XBOSS_HOLD_GRACE=2 _xboss_read_holder "$c9/home/.ffxu-mp-hold.q"
if [[ -n $_xboss_current_holder || -e $c9/home/.ffxu-mp-hold.q/.holder || $_xboss_stale_holder != *'tmc state-40.json exited'* ]]; then
    printf 'FAIL case 9a (past grace): current=(%s) stale=(%s) holder_exists=%s\n' \
        "$_xboss_current_holder" "$_xboss_stale_holder" "$(test -f "$c9/home/.ffxu-mp-hold.q/.holder" && echo yes || echo no)" >&2
    exit 1
fi

# 9b: Live wrapper ticket ahead of waiter-B whose recorded player_pid exited past grace -> skipped in _xboss_scan_queue,
# allowing waiter-B to acquire the lock immediately.
bash -c 'exit 0' &
p_dead_player=$!
wait "$p_dead_player" || true
cat > "$c9/home/.ffxu-mp-hold.q/1-0000000001" <<EOF
$p_wrap9 $wrap9_start stuck-ticket-wrapper
player_pid=$p_dead_player
player_start=1
EOF
printf '1\n' > "$c9/home/.ffxu-mp-hold.q/.counter"

order9=$c9/order.txt
HOME=$c9/home FFXU_MP_QUEUE_FILE=$mpq9 FFXU_XBOSS_HOLD_POLL=0.05 FFXU_XBOSS_HOLD_GRACE=1 \
    WORKER_HOLD_SECS=0.05 "$tmp/worker.sh" "$helper" normal waiter-B "$order9" "" "" \
    >"$c9/b.out" 2>"$c9/b.err" &
p_b9=$!; bg_pids+=("$p_b9")
wait "$p_b9"

mapfile -t got9 < "$order9"
if [[ "${got9[*]}" != "waiter-B" ]]; then
    printf 'FAIL case 9b: waiter-B did not skip stuck ticket (got: %s)\n' "${got9[*]}" >&2
    exit 1
fi
[[ ! -e $c9/home/.ffxu-mp-hold.q/1-0000000001 ]] || { printf 'FAIL case 9b: stuck ticket not removed\n' >&2; exit 1; }
kill "$p_wrap9" 2>/dev/null || true
wait "$p_wrap9" 2>/dev/null || true

# --------------------------------------------------------------------------------
# Case 10: Older state-*.json in same data_dir, dirty tmc stop, and game_pid reuse
# --------------------------------------------------------------------------------
c10=$tmp/case10
mkdir -p "$c10/home/.ffxu-mp-hold.q" "$c10/tmc-state"
mpq10=$c10/queue.md
printf '%s\n' '- 10:00 mp1 HOLDS 24 (test hold)' > "$mpq10"

sleep 30 &
p_live10=$!; bg_pids+=("$p_live10")
_xboss_pid_info "$p_live10"
live10_start=$_xboss_proc_start
data10="$c10/reused/data"
now10=$(date +%s)

# 10a: Older exited state-40.json for the same data_dir (launched & exited BEFORE holder acquired) must NOT evict live holder.
cat > "$c10/tmc-state/state-40.json" <<EOF
{"game":"ffxu","phase":"exited","exit_code":0,"launched_epoch":$((now10 - 120)),"ended_epoch":$((now10 - 90)),"argv":["/player","--data-dir=$data10"]}
EOF
cat > "$c10/home/.ffxu-mp-hold.q/.holder" <<EOF
$p_live10 $live10_start new-holder-same-dir
acquired=$now10
data_dir=$data10
EOF
FFXU_XBOSS_TMC_STATE_DIR="$c10/tmc-state" FFXU_XBOSS_HOLD_GRACE=1 _xboss_read_holder "$c10/home/.ffxu-mp-hold.q"
if [[ $_xboss_current_holder != "new-holder-same-dir" || ! -f $c10/home/.ffxu-mp-hold.q/.holder ]]; then
    printf 'FAIL case 10a (older state file evicted new live holder): current=(%s) stale=(%s)\n' \
        "$_xboss_current_holder" "$_xboss_stale_holder" >&2
    exit 1
fi

# 10b: Same older exited state-40.json must NOT evict a live queued waiter ticket in _xboss_scan_queue.
cat > "$c10/home/.ffxu-mp-hold.q/1-0000000001" <<EOF
$p_live10 $live10_start queued-waiter-same-dir
created=$now10
data_dir=$data10
EOF
cat > "$c10/home/.ffxu-mp-hold.q/1-0000000002" <<EOF
$$ $(_xboss_pid_info "$$"; printf '%s' "$_xboss_proc_start") self-waiter
created=$now10
EOF
FFXU_XBOSS_TMC_STATE_DIR="$c10/tmc-state" FFXU_XBOSS_HOLD_GRACE=1 _xboss_scan_queue "$c10/home/.ffxu-mp-hold.q" "$c10/home/.ffxu-mp-hold.q/1-0000000002"
if [[ $_xboss_my_pos != 2 || $_xboss_first_note != "queued-waiter-same-dir" || ! -f $c10/home/.ffxu-mp-hold.q/1-0000000001 ]]; then
    printf 'FAIL case 10b (older state file evicted queued waiter): pos=%s first=(%s) exists=%s\n' \
        "$_xboss_my_pos" "$_xboss_first_note" "$(test -f "$c10/home/.ffxu-mp-hold.q/1-0000000001" && echo yes || echo no)" >&2
    exit 1
fi
rm -f -- "$c10/home/.ffxu-mp-hold.q/1-0000000001" "$c10/home/.ffxu-mp-hold.q/1-0000000002"

# 10c: Dirty tmc stop with a still-alive remaining_pids entry must NOT be treated as exited.
sleep 30 &
p_rem10=$!; bg_pids+=("$p_rem10")
cat > "$c10/tmc-state/state-40.json" <<EOF
{"game":"ffxu","phase":"stopped","exit_code":null,"dirty":true,"remaining_pids":[$p_rem10],"launched_epoch":$((now10 - 20)),"stopped_at":"$(date -d "@$((now10 - 10))" +%Y-%m-%dT%H:%M:%S)","argv":["/player","--data-dir=$data10"]}
EOF
cat > "$c10/home/.ffxu-mp-hold.q/.holder" <<EOF
$p_live10 $live10_start dirty-stop-holder
acquired=$((now10 - 25))
data_dir=$data10
EOF
FFXU_XBOSS_TMC_STATE_DIR="$c10/tmc-state" FFXU_XBOSS_HOLD_GRACE=1 _xboss_read_holder "$c10/home/.ffxu-mp-hold.q"
if [[ $_xboss_current_holder != "dirty-stop-holder" || ! -f $c10/home/.ffxu-mp-hold.q/.holder ]]; then
    printf 'FAIL case 10c (dirty stop with live remaining pid evicted holder): current=(%s) stale=(%s)\n' \
        "$_xboss_current_holder" "$_xboss_stale_holder" >&2
    exit 1
fi
kill "$p_rem10" 2>/dev/null || true
wait "$p_rem10" 2>/dev/null || true

# 10d: PID reuse on game_pid (started_epoch 120s ago, but game_pid was spawned just now) IS detected as game_dead,
# while a live game_pid with matching started_epoch is kept active.
sleep 30 &
p_game10=$!; bg_pids+=("$p_game10")
now10d=$(date +%s)
cat > "$c10/tmc-state/state-40.json" <<EOF
{"game":"ffxu","phase":"running","game_pid":$p_game10,"launched_epoch":$((now10d - 1)),"started_epoch":$now10d,"argv":["/player","--data-dir=$data10"]}
EOF
cat > "$c10/home/.ffxu-mp-hold.q/.holder" <<EOF
$p_live10 $live10_start live-game-holder
acquired=$((now10d - 2))
data_dir=$data10
EOF
FFXU_XBOSS_TMC_STATE_DIR="$c10/tmc-state" FFXU_XBOSS_HOLD_GRACE=0 _xboss_read_holder "$c10/home/.ffxu-mp-hold.q"
if [[ $_xboss_current_holder != "live-game-holder" || ! -f $c10/home/.ffxu-mp-hold.q/.holder ]]; then
    printf 'FAIL case 10d (live game with matching started_epoch wrongly skipped): current=(%s) stale=(%s)\n' \
        "$_xboss_current_holder" "$_xboss_stale_holder" >&2
    exit 1
fi
# Now simulate PID reuse: state says game started 120s ago, while p_game10 actually started now.
cat > "$c10/tmc-state/state-40.json" <<EOF
{"game":"ffxu","phase":"running","game_pid":$p_game10,"launched_epoch":$((now10d - 125)),"started_epoch":$((now10d - 120)),"argv":["/player","--data-dir=$data10"]}
EOF
cat > "$c10/home/.ffxu-mp-hold.q/.holder" <<EOF
$p_live10 $live10_start reused-pid-holder
acquired=$((now10d - 130))
data_dir=$data10
EOF
FFXU_XBOSS_TMC_STATE_DIR="$c10/tmc-state" FFXU_XBOSS_HOLD_GRACE=0 _xboss_read_holder "$c10/home/.ffxu-mp-hold.q"
if [[ -n $_xboss_current_holder || -e $c10/home/.ffxu-mp-hold.q/.holder || $_xboss_stale_holder != *"player pid $p_game10 exited"* ]]; then
    printf 'FAIL case 10d (PID reuse on game_pid not detected): current=(%s) stale=(%s)\n' \
        "$_xboss_current_holder" "$_xboss_stale_holder" >&2
    exit 1
fi
kill "$p_game10" "$p_live10" 2>/dev/null || true
wait "$p_game10" "$p_live10" 2>/dev/null || true

# --------------------------------------------------------------------------------
# Case 11: Stale-holder eviction never deletes a newer live holder's .holder and
# never allows two exclusive holders in at once.
# --------------------------------------------------------------------------------
c11=$tmp/case11
mkdir -p "$c11/home/.ffxu-mp-hold.q" "$c11/tmc-state"
mpq11=$c11/queue.md
printf '%s\n' '- 10:00 mp1 HOLDS 24 (test hold)' > "$mpq11"

# 11a: While _xboss_read_holder is scanning an old stale holder, a new live holder replaces .holder.
# _xboss_read_holder must NOT unlink the new holder's .holder.
sleep 30 &
p_old11=$!; bg_pids+=("$p_old11")
sleep 30 &
p_new11=$!; bg_pids+=("$p_new11")
_xboss_pid_info "$p_old11"; old11_start=$_xboss_proc_start
_xboss_pid_info "$p_new11"; new11_start=$_xboss_proc_start
cat > "$c11/home/.ffxu-mp-hold.q/.holder" <<EOF
$p_old11 $old11_start old-stale-holder
acquired=$(($(date +%s) - 30))
data_dir=$c11/old/data
EOF
(
    # shellcheck disable=SC1090
    . "$helper"
    _xboss_entry_exited_past_grace() {
        _xboss_stale_reason="tmc state-40.json exited 20s ago"
        # Simulate another holder taking the lock and replacing .holder mid-scan.
        printf '%s %s new-live-holder\nacquired=%s\n' "$p_new11" "$new11_start" "$(date +%s)" > "$c11/home/.ffxu-mp-hold.q/.holder"
        return 0
    }
    _xboss_read_holder "$c11/home/.ffxu-mp-hold.q"
)
if [[ ! -f $c11/home/.ffxu-mp-hold.q/.holder ]] || ! grep -q '^'"$p_new11 $new11_start new-live-holder"'$' "$c11/home/.ffxu-mp-hold.q/.holder"; then
    printf 'FAIL case 11a: stale-holder eviction deleted or clobbered newer live .holder (%s)\n' \
        "$(cat "$c11/home/.ffxu-mp-hold.q/.holder" 2>/dev/null || echo MISSING)" >&2
    exit 1
fi
kill "$p_old11" "$p_new11" 2>/dev/null || true
wait "$p_old11" "$p_new11" 2>/dev/null || true
rm -f -- "$c11/home/.ffxu-mp-hold.q/.holder"

# 11b: Even when .holder is evicted as stale (its tmc exited past grace), a second exclusive waiter
# cannot enter while fd 7 is still locked by the first holder.
order11=$c11/order.txt
data11="$c11/h0/data"
HOME=$c11/home FFXU_MP_QUEUE_FILE=$mpq11 FFXU_XBOSS_HOLD_POLL=0.05 FFXU_XBOSS_HOLD_DATA_DIR=$data11 \
    "$tmp/worker.sh" "$helper" normal stuck-fd7-holder "$order11" "$c11/h0.started" "$c11/h0.release" \
    > "$c11/h0.out" 2> "$c11/h0.err" &
p_h11=$!; bg_pids+=("$p_h11")
wait_for_file "$c11/h0.started"

now11=$(date +%s)
# Waiter 1 sees .holder evicted past grace (grace=0, ended_epoch >= acquired).
cat > "$c11/tmc-state/state-40.json" <<EOF
{"game":"ffxu","phase":"exited","exit_code":0,"launched_epoch":$now11,"ended_epoch":$now11,"argv":["/player","--data-dir=$data11"]}
EOF
HOME=$c11/home FFXU_MP_QUEUE_FILE=$mpq11 FFXU_XBOSS_TMC_STATE_DIR="$c11/tmc-state" \
    FFXU_XBOSS_HOLD_POLL=0.05 FFXU_XBOSS_HOLD_GRACE=0 FFXU_XBOSS_HOLD_LOG_EVERY=1 \
    "$tmp/worker.sh" "$helper" normal waiter-exclusive "$order11" "$c11/w1.started" "$c11/w1.release" \
    > "$c11/w1.out" 2> "$c11/w1.err" &
p_w11=$!; bg_pids+=("$p_w11")

for _ in $(seq 1 60); do
    grep -q 'stuck holder skipped:' "$c11/w1.err" 2>/dev/null && break
    sleep 0.05
done
grep -q 'stuck holder skipped:.*kernel flock still held' "$c11/w1.err" || {
    printf 'FAIL case 11b: waiter did not report skipped stale holder:\n%s\n' "$(cat "$c11/w1.err")" >&2; exit 1
}
sleep 0.15
if [[ -e $c11/w1.started ]]; then
    printf 'FAIL case 11b: second exclusive holder entered while fd 7 was still held!\n' >&2
    exit 1
fi
: > "$c11/h0.release"
wait_for_file "$c11/w1.started"
: > "$c11/w1.release"
wait "$p_h11" "$p_w11"
mapfile -t got11 < "$order11"
if [[ "${got11[*]}" != "stuck-fd7-holder waiter-exclusive" ]]; then
    printf 'FAIL case 11b: got (%s), want (stuck-fd7-holder waiter-exclusive)\n' "${got11[*]}" >&2
    exit 1
fi

# --------------------------------------------------------------------------------
# Case 12: Player's own --timeout exit 124 (tmc exits 124 before runner cap) must
# preserve exit 124, release lock, and NOT falsely report "x-boss runner cap reached".
# --------------------------------------------------------------------------------
c12=$tmp/case12
setup_xleft_case "$c12"
cat > "$c12/home/src/tm-ci-lease/tmc" <<'EOF'
#!/usr/bin/env bash
printf 'EXITED with code 124 (run limit reached)\n'
exit 124
EOF
chmod +x "$c12/home/src/tm-ci-lease/tmc"

rc12=0
PATH="$tmp/bin:$PATH" HOME="$c12/home" FFXU_MP_QUEUE_FILE="$c12/queue.md" \
    FFXU_XLEFT_DIR="$c12/remote" FFXU_XLEFT_GAME="$c12/game" FFXU_LOG_SCAN=off \
    FFXU_XBOSS_HOLD_POLL=0.05 FFXU_XBOSS_HOLD_MARGIN=20 FFXU_XBOSS_HOLD_FLUSH_TIMEOUT=2 \
    "$tmp/repo/tools/xleft.sh" --host x-boss run --headless --timeout 10 -- --own-timeout \
    >"$c12/xleft.out" 2>"$c12/xleft.err" || rc12=$?
if [[ $rc12 != 124 ]]; then
    printf 'FAIL case 12: expected exit 124, got %s\n' "$rc12" >&2; exit 1
fi
if ! flock -n "$c12/home/.ffxu-mp-hold.lock" true 2>/dev/null; then
    printf 'FAIL case 12: hold lock still held after player timeout\n' >&2; exit 1
fi
if grep -q 'x-boss runner cap' "$c12/xleft.err"; then
    printf 'FAIL case 12: falsely reported runner cap on player own exit 124:\n%s\n' "$(cat "$c12/xleft.err")" >&2
    exit 1
fi
grep -q 'EXITED with code 124 (run limit reached)' "$c12/xleft.out" || {
    printf 'FAIL case 12: tmc stdout missing:\n%s\n' "$(cat "$c12/xleft.out")" >&2; exit 1
}

# Helper stub tmc that launches a detached background "player" and writes state-40.json,
# and supports `tmc stop --game ffxu -i 40` (verifying fd 7 is still locked during stop).
write_detached_tmc_stub() {
    local dst=$1
    cat > "$dst" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
cmd=${1:-}
shift || true
if [[ $cmd == stop ]]; then
    inst=""
    while (( $# > 0 )); do
        case $1 in
            -i) inst=$2; shift 2 ;;
            *) shift ;;
        esac
    done
    # Verify the hold lock is STILL held while stopping the detached player (fd 7 not released early!).
    if flock -n "$HOME/.ffxu-mp-hold.lock" true 2>/dev/null; then
        printf 'EARLY_RELEASE\n' > "$TMC_STOP_LOG"
    else
        printf 'HELD_DURING_STOP:%s\n' "$inst" > "$TMC_STOP_LOG"
    fi
    if [[ -f $DETACHED_PID_FILE ]]; then
        dpid=$(cat "$DETACHED_PID_FILE")
        kill -TERM "$dpid" 2>/dev/null || true
        sleep 0.05
        kill -KILL "$dpid" 2>/dev/null || true
    fi
    if [[ -f $FFXU_XBOSS_TMC_STATE_DIR/state-${inst}.json ]]; then
        printf '{"game":"ffxu","phase":"stopped","exit_code":143,"stopped_at":"%s"}\n' "$(date +%Y-%m-%dT%H:%M:%S)" \
            > "$FFXU_XBOSS_TMC_STATE_DIR/state-${inst}.json"
    fi
    exit 0
fi
# launch: extract --exe-arg=--data-dir=...
data_arg=""
for a in "$@"; do
    case $a in
        --exe-arg=--data-dir=*) data_arg=${a#--exe-arg=} ;;
    esac
done
setsid sleep 60 </dev/null >/dev/null 2>&1 &
dpid=$!
printf '%s\n' "$dpid" > "$DETACHED_PID_FILE"
mkdir -p "$FFXU_XBOSS_TMC_STATE_DIR"
now=$(date +%s)
cat > "$FFXU_XBOSS_TMC_STATE_DIR/state-40.json" <<JSON
{"game":"ffxu","phase":"running","game_pid":$dpid,"launched_epoch":$now,"started_epoch":$now,"argv":["/player","$data_arg"]}
JSON
: > "$TMC_STARTED"
sleep 60
EOF
    chmod +x "$dst"
}

# --------------------------------------------------------------------------------
# Case 13: Runner cap firing stops detached tmc player BEFORE releasing fd 7.
# --------------------------------------------------------------------------------
c13=$tmp/case13
setup_xleft_case "$c13"
mkdir -p "$c13/tmc-state"
write_detached_tmc_stub "$c13/home/src/tm-ci-lease/tmc"

rc13=0
PATH="$tmp/bin:$PATH" HOME="$c13/home" FFXU_MP_QUEUE_FILE="$c13/queue.md" \
    FFXU_XLEFT_DIR="$c13/remote" FFXU_XLEFT_GAME="$c13/game" FFXU_LOG_SCAN=off \
    FFXU_XBOSS_HOLD_POLL=0.05 FFXU_XBOSS_HOLD_MARGIN=1 FFXU_XBOSS_HOLD_KILL_AFTER=1 FFXU_XBOSS_HOLD_FLUSH_TIMEOUT=2 \
    FFXU_XBOSS_TMC_STATE_DIR="$c13/tmc-state" \
    TMC_STARTED="$c13/tmc.started" DETACHED_PID_FILE="$c13/detached.pid" TMC_STOP_LOG="$c13/stop.log" \
    "$tmp/repo/tools/xleft.sh" --host x-boss run --headless --timeout 1 -- --hang-detached \
    >"$c13/xleft.out" 2>"$c13/xleft.err" || rc13=$?
if [[ $rc13 != 124 && $rc13 != 137 ]]; then
    printf 'FAIL case 13: expected 124/137, got %s (err: %s)\n' "$rc13" "$(cat "$c13/xleft.err")" >&2; exit 1
fi
dpid13=$(cat "$c13/detached.pid")
bg_pids+=("$dpid13")
if [[ ! -f $c13/stop.log ]] || [[ $(cat "$c13/stop.log") != "HELD_DURING_STOP:40" ]]; then
    printf 'FAIL case 13: expected tmc stop -i 40 while lock held, got (%s)\n' "$(cat "$c13/stop.log" 2>/dev/null || echo NOT_CALLED)" >&2
    exit 1
fi
if kill -0 "$dpid13" 2>/dev/null; then
    kill -KILL "$dpid13" 2>/dev/null || true
    printf 'FAIL case 13: detached player pid %s survived runner cap\n' "$dpid13" >&2; exit 1
fi
if ! flock -n "$c13/home/.ffxu-mp-hold.lock" true 2>/dev/null; then
    printf 'FAIL case 13: lock still held after runner cap\n' >&2; exit 1
fi
[[ ! -e $c13/home/.ffxu-mp-hold.q/.holder ]] || { printf 'FAIL case 13: leftover .holder\n' >&2; exit 1; }
grep -q 'x-boss runner cap (2s) reached' "$c13/xleft.err" || {
    printf 'FAIL case 13: missing runner cap msg:\n%s\n' "$(cat "$c13/xleft.err")" >&2; exit 1
}

# --------------------------------------------------------------------------------
# Case 14: SIGTERM and SIGHUP to remote runner stop detached tmc player BEFORE releasing fd 7.
# --------------------------------------------------------------------------------
for sig_spec in "TERM:143" "HUP:129"; do
    sig_name=${sig_spec%%:*}
    want_rc=${sig_spec#*:}
    c14="$tmp/case14_$sig_name"
    setup_xleft_case "$c14"
    mkdir -p "$c14/tmc-state"
    write_detached_tmc_stub "$c14/home/src/tm-ci-lease/tmc"

    PATH="$tmp/bin:$PATH" HOME="$c14/home" FFXU_MP_QUEUE_FILE="$c14/queue.md" \
        FFXU_XLEFT_DIR="$c14/remote" FFXU_XLEFT_GAME="$c14/game" FFXU_LOG_SCAN=off \
        FFXU_XBOSS_HOLD_POLL=0.05 FFXU_XBOSS_HOLD_MARGIN=10 FFXU_XBOSS_HOLD_FLUSH_TIMEOUT=2 \
        FFXU_XBOSS_TMC_STATE_DIR="$c14/tmc-state" \
        FAKE_SSH_RUNNER_PID_FILE="$c14/runner.pid" \
        TMC_STARTED="$c14/tmc.started" DETACHED_PID_FILE="$c14/detached.pid" TMC_STOP_LOG="$c14/stop.log" \
        "$tmp/repo/tools/xleft.sh" --host x-boss run --headless --timeout 30 -- --sig-test \
        >"$c14/xleft.out" 2>"$c14/xleft.err" &
    p_c14=$!; bg_pids+=("$p_c14")
    wait_for_file "$c14/tmc.started"
    wait_for_file "$c14/runner.pid"
    runner14=$(cat "$c14/runner.pid")
    dpid14=$(cat "$c14/detached.pid")
    bg_pids+=("$dpid14")

    kill "-$sig_name" "$runner14"
    rc14=0
    wait "$p_c14" || rc14=$?
    if [[ $rc14 != "$want_rc" ]]; then
        printf 'FAIL case 14 (%s): expected exit %s, got %s\n' "$sig_name" "$want_rc" "$rc14" >&2; exit 1
    fi
    if [[ ! -f $c14/stop.log ]] || [[ $(cat "$c14/stop.log") != "HELD_DURING_STOP:40" ]]; then
        printf 'FAIL case 14 (%s): expected tmc stop -i 40 while lock held, got (%s)\n' \
            "$sig_name" "$(cat "$c14/stop.log" 2>/dev/null || echo NOT_CALLED)" >&2
        exit 1
    fi
    if kill -0 "$dpid14" 2>/dev/null; then
        kill -KILL "$dpid14" 2>/dev/null || true
        printf 'FAIL case 14 (%s): detached player pid %s survived %s\n' "$sig_name" "$dpid14" "$sig_name" >&2; exit 1
    fi
    if ! flock -n "$c14/home/.ffxu-mp-hold.lock" true 2>/dev/null; then
        printf 'FAIL case 14 (%s): lock still held after %s\n' "$sig_name" "$sig_name" >&2; exit 1
    fi
    [[ ! -e $c14/home/.ffxu-mp-hold.q/.holder ]] || { printf 'FAIL case 14 (%s): leftover .holder\n' "$sig_name" >&2; exit 1; }
done

# --------------------------------------------------------------------------------
# Case 15: tmc status 75 and "every instance in use" retries on x-boss keep fd 7
# held across retries, never leak fd 7 to tmc, and release right after exit.
# --------------------------------------------------------------------------------
c15=$tmp/case15
setup_xleft_case "$c15"
mkdir -p "$c15/fastbin"
real_sleep=$(command -v sleep)
cat > "$c15/fastbin/sleep" <<EOF
#!/usr/bin/env bash
if [[ \${1:-} == 5 || \${1:-} == 15 ]]; then exec "$real_sleep" 0.05; fi
exec "$real_sleep" "\$@"
EOF
chmod +x "$c15/fastbin/sleep"
cat > "$c15/home/src/tm-ci-lease/tmc" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
if [[ -e /proc/$$/fd/7 ]]; then
    printf 'FAIL: tmc inherited fd 7\n' >&2; exit 99
fi
if flock -n "$HOME/.ffxu-mp-hold.lock" true 2>/dev/null; then
    printf 'FAIL: hold lock not held on tmc attempt\n' >&2; exit 98
fi
n=$(( $(cat "$TMC_CALLS" 2>/dev/null || echo 0) + 1 ))
printf '%s\n' "$n" > "$TMC_CALLS"
case $n in
    1) echo 'another FFX Unity launch is in progress; retry later' >&2; exit 75 ;;
    2) echo 'launch --game ffxu: every instance number in 40-49 is in use' >&2; exit 1 ;;
    3) echo 'ffx selftest: PASS (retry-smoke)'; exit 0 ;;
esac
EOF
chmod +x "$c15/home/src/tm-ci-lease/tmc"

rc15=0
PATH="$c15/fastbin:$tmp/bin:$PATH" HOME="$c15/home" FFXU_MP_QUEUE_FILE="$c15/queue.md" \
    FFXU_XLEFT_DIR="$c15/remote" FFXU_XLEFT_GAME="$c15/game" FFXU_LOG_SCAN=off \
    FFXU_XBOSS_HOLD_POLL=0.05 FFXU_XBOSS_HOLD_MARGIN=10 FFXU_XBOSS_HOLD_FLUSH_TIMEOUT=2 \
    TMC_CALLS="$c15/calls" \
    "$tmp/repo/tools/xleft.sh" --host x-boss run --headless --timeout 10 -- --retry-smoke \
    >"$c15/xleft.out" 2>"$c15/xleft.err" || rc15=$?
if [[ $rc15 != 0 || $(cat "$c15/calls" 2>/dev/null || echo 0) != 3 ]]; then
    printf 'FAIL case 15: rc=%s calls=%s err:\n%s\n' "$rc15" "$(cat "$c15/calls" 2>/dev/null || echo 0)" "$(cat "$c15/xleft.err")" >&2
    exit 1
fi
if ! flock -n "$c15/home/.ffxu-mp-hold.lock" true 2>/dev/null; then
    printf 'FAIL case 15: lock still held after retries finished\n' >&2; exit 1
fi
grep -q 'ffx selftest: PASS (retry-smoke)' "$c15/xleft.out" || {
    printf 'FAIL case 15: missing stdout:\n%s\n' "$(cat "$c15/xleft.out")" >&2; exit 1
}
grep -q 'retry 1/24 in 5 s' "$c15/xleft.err" && grep -q 'retry 1/240 in 15 s' "$c15/xleft.err" && grep -q 'x-boss run .* exit 0' "$c15/xleft.err" || {
    printf 'FAIL case 15: missing retry/exit lines in stderr:\n%s\n' "$(cat "$c15/xleft.err")" >&2; exit 1
}

printf 'xboss hold queue test: PASS (15 cases)\n'
