# shellcheck shell=bash
# FIFO ticket queue with release priority for x-boss's ffx-multiplayer hold.
# Sourced by tools/xleft.sh on x-boss and directly by tools/tests/test_xboss_hold_queue.sh.
#
# While the newest HOLDS/RELEASED line in ffx-multiplayer's queue file is a HOLDS, at most one FFXU player runs on
# x-boss at a time. Every player holds ~/.ffxu-mp-hold.lock (fd 7, until it exits):
# - Outside a HOLDS: no ticket is taken and the queue dir is untouched; the player takes flock -s 7 (shared).
# - Under a HOLDS: a waiter takes a monotonic ticket in ~/.ffxu-mp-hold.q/ named <prio>-<10-digit-seq> (0- for
#   FFXU_XBOSS_PRIORITY=release, 1- for others) under a short flock on .counter.lock, containing "<pid> <start> <note>"
#   (plus optional key=value metadata lines for data_dir/player_pid).
#   The lowest live ticket (PID alive, non-zombie, same /proc start time, and its tmc instance or player PID not exited
#   past FFXU_XBOSS_HOLD_GRACE) takes flock -n -x 7 (exclusive, so it still waits for any player that started before the
#   hold), records itself as .holder, and drops its ticket. Dead or exited-past-grace tickets and .holder records are
#   skipped and removed; EXIT/HUP/INT/TERM traps remove our ticket and holder record and close fd 7. If RELEASED lands
#   while waiting, the waiter drops its ticket and falls back to flock -s 7.

xboss_mp_holds() {
    local mpq=${FFXU_MP_QUEUE_FILE:-/data/ff33-wt/notes/mp-common/queue-when-24-25-free.md}
    [[ -r $mpq ]] || return 1
    local last
    last=$(grep -E '^- [0-9]{1,2}:[0-9]{2} [A-Za-z0-9_-]+ (HOLDS|RELEASED) ' "$mpq" | tail -n 1 || true)
    [[ $last == *' HOLDS '* ]]
}

_xboss_pid_info() {
    local pid=$1 stat_line rest
    local -a fields=()
    _xboss_proc_state=""
    _xboss_proc_start=""
    [[ $pid =~ ^[1-9][0-9]*$ && -r /proc/$pid/stat ]] || return 1
    { IFS= read -r stat_line < "/proc/$pid/stat"; } 2>/dev/null || return 1
    rest=${stat_line##*) }
    read -r -a fields <<< "$rest"
    _xboss_proc_state=${fields[0]:-}
    _xboss_proc_start=${fields[19]:-}
    [[ -n $_xboss_proc_state && -n $_xboss_proc_start ]]
}

_xboss_pid_alive() {
    local pid=$1 expected_start=${2:-}
    _xboss_pid_info "$pid" || return 1
    case $_xboss_proc_state in
        Z|X|x) return 1 ;;
    esac
    if [[ -n $expected_start && $_xboss_proc_start != "$expected_start" ]]; then
        return 1
    fi
    return 0
}

_xboss_ordinal() {
    local n=$1 mod100=$(( $1 % 100 )) mod10=$(( $1 % 10 ))
    if (( mod100 >= 11 && mod100 <= 13 )); then
        printf '%dth' "$n"
    elif (( mod10 == 1 )); then
        printf '%dst' "$n"
    elif (( mod10 == 2 )); then
        printf '%dnd' "$n"
    elif (( mod10 == 3 )); then
        printf '%drd' "$n"
    else
        printf '%dth' "$n"
    fi
}

_xboss_log_stderr() {
    local msg=$1
    if [[ -f /dev/fd/2 || -c /dev/fd/2 ]]; then
        printf '%s\n' "$msg" >&2
    else
        timeout --kill-after=1 2 printf '%s\n' "$msg" >&2 7>&- 2>/dev/null || true
    fi
}

_xboss_write_entry_body() {
    local note=$1 ts_key=${2:-} ts_val=${3:-}
    printf '%s %s %s\n' "$_XBOSS_HOLD_PID" "$_XBOSS_HOLD_START" "$note"
    if [[ -n $ts_key && -n $ts_val ]]; then
        printf '%s=%s\n' "$ts_key" "$ts_val"
    fi
    if [[ -n ${_XBOSS_HOLD_DATA_DIR:-} ]]; then
        printf 'data_dir=%s\n' "$_XBOSS_HOLD_DATA_DIR"
    fi
    if [[ -n ${_XBOSS_HOLD_PLAYER_PID:-} ]]; then
        printf 'player_pid=%s\n' "$_XBOSS_HOLD_PLAYER_PID"
        if [[ -n ${_XBOSS_HOLD_PLAYER_START:-} ]]; then
            printf 'player_start=%s\n' "$_XBOSS_HOLD_PLAYER_START"
        fi
    fi
}

_xboss_parse_entry() {
    local f=$1 line key val
    _xboss_entry_pid=""
    _xboss_entry_start=""
    _xboss_entry_note=""
    _xboss_entry_data_dir=""
    _xboss_entry_player_pid=""
    _xboss_entry_player_start=""
    _xboss_entry_acquired=""
    _xboss_entry_created=""
    _xboss_entry_min_epoch=""
    {
        IFS=' ' read -r _xboss_entry_pid _xboss_entry_start _xboss_entry_note || return 1
        while IFS= read -r line || [[ -n $line ]]; do
            [[ $line == *=* ]] || continue
            key=${line%%=*}
            val=${line#*=}
            case $key in
                acquired) _xboss_entry_acquired=$val ;;
                created) _xboss_entry_created=$val ;;
                data_dir) _xboss_entry_data_dir=$val ;;
                player_pid) _xboss_entry_player_pid=$val ;;
                player_start) _xboss_entry_player_start=$val ;;
            esac
        done
    } < "$f" 2>/dev/null || return 1
    _xboss_entry_min_epoch=${_xboss_entry_acquired:-$_xboss_entry_created}
    [[ -n $_xboss_entry_pid ]]
}

_xboss_tmc_state_check() {
    local tmc_dir=$1 data_dir=$2 min_epoch=${3:-}
    [[ -n $data_dir && -d $tmc_dir ]] || return 1
    python3 -I - "$tmc_dir" "$data_dir" "$min_epoch" 7>&- 2>/dev/null <<'PY'
import glob, json, os, sys, time

tmc_dir, data_dir = sys.argv[1], sys.argv[2]
min_ep = None
if len(sys.argv) > 3 and sys.argv[3]:
    try:
        min_ep = float(sys.argv[3])
    except ValueError:
        min_ep = None

def boot_time():
    try:
        with open("/proc/stat", encoding="utf-8") as fh:
            for line in fh:
                if line.startswith("btime "):
                    return float(line.split()[1])
    except (OSError, ValueError, IndexError):
        pass
    return None

_BTIME = None
_CLK_TCK = None

def pid_alive(pid, expected_started_ep=None):
    global _BTIME, _CLK_TCK
    try:
        with open(f"/proc/{pid}/stat", encoding="utf-8") as fh:
            stat_line = fh.read()
        rest = stat_line.rsplit(") ", 1)[1].split()
        if not rest or rest[0] in ("Z", "X", "x"):
            return False
        if expected_started_ep is not None and len(rest) > 19:
            if _BTIME is None:
                _BTIME = boot_time()
            if _CLK_TCK is None:
                try:
                    _CLK_TCK = float(os.sysconf("SC_CLK_TCK"))
                except (OSError, ValueError):
                    _CLK_TCK = 0.0
            if _BTIME is not None and _CLK_TCK:
                proc_start = _BTIME + int(rest[19]) / _CLK_TCK
                if proc_start < expected_started_ep - 5.0 or proc_start > expected_started_ep + 30.0:
                    return False
        return True
    except (OSError, IndexError, ValueError):
        return False

def parse_iso_local(ts):
    if isinstance(ts, str) and ts:
        try:
            return time.mktime(time.strptime(ts, "%Y-%m-%dT%H:%M:%S"))
        except ValueError:
            pass
    return None

want = "--data-dir=" + data_dir
best = None
best_key = (-1.0, "")
for path in sorted(glob.glob(os.path.join(tmc_dir, "state-*.json"))):
    try:
        with open(path, encoding="utf-8") as fh:
            d = json.load(fh)
    except (OSError, ValueError):
        continue
    if not isinstance(d, dict):
        continue
    argv = d.get("argv") or []
    if want not in argv:
        continue
    lval = None
    for fld in ("launched_epoch", "started_epoch"):
        v = d.get(fld)
        if isinstance(v, (int, float)):
            lval = float(v)
            break
    if lval is None:
        lval = parse_iso_local(d.get("launched_at"))
    if lval is None:
        try:
            lval = os.path.getmtime(path)
        except OSError:
            lval = 0.0
    if min_ep is not None and lval < min_ep - 2.0:
        continue
    key = (lval, path)
    if key >= best_key:
        best_key = key
        best = (path, d)

if best is None:
    print("none")
    sys.exit(0)

path, d = best
inst = os.path.basename(path)
if d.get("dirty"):
    for rp in (d.get("remaining_pids") or []):
        if isinstance(rp, int) and rp > 0 and pid_alive(rp):
            print("active")
            sys.exit(0)

phase = d.get("phase") or ""
if "exit_code" in d or "stopped_at" in d or phase in ("exited", "stopped"):
    exit_ep = None
    if isinstance(d.get("ended_epoch"), (int, float)):
        exit_ep = float(d["ended_epoch"])
    else:
        for fld in ("ended_at", "stopped_at"):
            exit_ep = parse_iso_local(d.get(fld))
            if exit_ep is not None:
                break
    if exit_ep is None:
        try:
            exit_ep = os.path.getmtime(path)
        except OSError:
            exit_ep = time.time()
    if min_ep is not None and exit_ep < min_ep:
        print("none")
        sys.exit(0)
    age = int(max(0.0, time.time() - exit_ep))
    print(f"exited {age} {inst}")
    sys.exit(0)

gpid = d.get("game_pid")
if phase == "running" and isinstance(gpid, int) and gpid > 0:
    started_ep = float(d["started_epoch"]) if isinstance(d.get("started_epoch"), (int, float)) else None
    if not pid_alive(gpid, started_ep):
        print(f"game_dead {gpid} {inst}")
        sys.exit(0)

print("active")
PY
}

_xboss_dead_age_check() {
    local dead_file=$1 grace=$2 now first_dead
    now=$(date +%s)
    if [[ -f $dead_file ]]; then
        IFS= read -r first_dead < "$dead_file" 2>/dev/null || first_dead=$now
    else
        first_dead=$now
        printf '%s\n' "$first_dead" > "$dead_file" 2>/dev/null || true
    fi
    [[ $first_dead =~ ^[0-9]+$ ]] || first_dead=$now
    _xboss_dead_age=$(( now - first_dead ))
    (( _xboss_dead_age >= grace ))
}

_xboss_entry_exited_past_grace() {
    local qdir=$1 epid=$2 estart=$3 data_dir=$4 player_pid=$5 player_start=$6 min_epoch=${7:-}
    local grace=${FFXU_XBOSS_HOLD_GRACE:-15}
    local tmc_dir=${FFXU_XBOSS_TMC_STATE_DIR:-$HOME/.local/share/ffxu-multibox}
    local st kind a b
    _xboss_stale_reason=""
    [[ $grace =~ ^[0-9]+$ ]] || grace=15

    if [[ -n $player_pid ]]; then
        if _xboss_pid_alive "$player_pid" "$player_start"; then
            rm -f -- "$qdir/.dead.${epid}.${estart}.pid" 2>/dev/null || true
            return 1
        fi
        if _xboss_dead_age_check "$qdir/.dead.${epid}.${estart}.pid" "$grace"; then
            _xboss_stale_reason="player pid $player_pid exited ${_xboss_dead_age}s ago"
            return 0
        fi
        return 1
    fi

    if [[ -n $data_dir && -d $tmc_dir ]]; then
        st=$(_xboss_tmc_state_check "$tmc_dir" "$data_dir" "$min_epoch" || true)
        kind=${st%% *}
        case $kind in
            exited)
                read -r _ a b <<< "$st"
                if [[ $a =~ ^[0-9]+$ ]] && (( a >= grace )); then
                    _xboss_stale_reason="tmc $b exited ${a}s ago"
                    return 0
                fi
                return 1
                ;;
            game_dead)
                read -r _ a b <<< "$st"
                if _xboss_dead_age_check "$qdir/.dead.${epid}.${estart}.tmc" "$grace"; then
                    _xboss_stale_reason="tmc $b player pid $a exited ${_xboss_dead_age}s ago"
                    return 0
                fi
                return 1
                ;;
            *)
                rm -f -- "$qdir/.dead.${epid}.${estart}.tmc" 2>/dev/null || true
                return 1
                ;;
        esac
    fi
    return 1
}

_xboss_take_ticket() {
    local qdir=$1 prio=$2 note=$3
    local cfd seq ticket tmp created
    mkdir -p -- "$qdir"
    exec {cfd}>"$qdir/.counter.lock"
    flock -x "$cfd" 7>&-
    seq=0
    if [[ -f $qdir/.counter ]]; then
        IFS= read -r seq < "$qdir/.counter" || true
    fi
    [[ $seq =~ ^[0-9]+$ ]] || seq=0
    seq=$((seq + 1))
    printf '%s\n' "$seq" > "$qdir/.counter"
    printf -v ticket '%s/%d-%010d' "$qdir" "$prio" "$seq"
    created=$(date +%s 2>/dev/null || echo 0)
    tmp="$qdir/.tmp.${_XBOSS_HOLD_PID}"
    _xboss_write_entry_body "$note" created "$created" > "$tmp"
    mv -f -- "$tmp" "$ticket"
    flock -u "$cfd" 7>&-
    exec {cfd}>&-
    _XBOSS_HOLD_TICKET=$ticket
}

_xboss_write_holder() {
    local qdir=$1 note=$2 tmp cfd
    mkdir -p -- "$qdir"
    if [[ -z ${_XBOSS_HOLD_ACQUIRED:-} ]]; then
        _XBOSS_HOLD_ACQUIRED=$(date +%s 2>/dev/null || echo 0)
    fi
    exec {cfd}>"$qdir/.counter.lock"
    flock -x "$cfd" 7>&-
    tmp="$qdir/.holder.tmp.${_XBOSS_HOLD_PID}"
    _xboss_write_entry_body "$note" acquired "$_XBOSS_HOLD_ACQUIRED" > "$tmp"
    mv -f -- "$tmp" "$qdir/.holder"
    flock -u "$cfd" 7>&-
    exec {cfd}>&-
    _XBOSS_HOLD_HOLDER_FILE="$qdir/.holder"
}

_xboss_remove_holder_if_matches() {
    local qdir=$1 want_pid=$2 want_start=$3
    [[ -f $qdir/.holder ]] || return 1
    local cfd hpid="" hstart="" hnote="" removed=1
    exec {cfd}>"$qdir/.counter.lock"
    flock -x "$cfd" 7>&-
    if [[ -f $qdir/.holder ]] && { IFS=' ' read -r hpid hstart hnote < "$qdir/.holder"; } 2>/dev/null; then
        if [[ $hpid == "$want_pid" && $hstart == "$want_start" ]]; then
            rm -f -- "$qdir/.holder" 2>/dev/null || true
            removed=0
        fi
    fi
    flock -u "$cfd" 7>&-
    exec {cfd}>&-
    return "$removed"
}

xboss_hold_set_player_pid() {
    local ppid=${1:-}
    _XBOSS_HOLD_PLAYER_PID=$ppid
    _XBOSS_HOLD_PLAYER_START=""
    if [[ -n $ppid ]] && _xboss_pid_info "$ppid"; then
        _XBOSS_HOLD_PLAYER_START=$_xboss_proc_start
    fi
    if [[ -n ${_XBOSS_HOLD_HOLDER_FILE:-} && -n ${_XBOSS_HOLD_QDIR:-} && -n ${_XBOSS_HOLD_NOTE:-} ]]; then
        _xboss_write_holder "$_XBOSS_HOLD_QDIR" "$_XBOSS_HOLD_NOTE"
    fi
}

_xboss_read_holder() {
    local qdir=$1
    _xboss_current_holder=""
    _xboss_stale_holder=""
    [[ -f $qdir/.holder ]] || return 0
    if ! _xboss_parse_entry "$qdir/.holder"; then
        return 0
    fi
    if ! _xboss_pid_alive "$_xboss_entry_pid" "$_xboss_entry_start"; then
        _xboss_remove_holder_if_matches "$qdir" "$_xboss_entry_pid" "$_xboss_entry_start" || true
        rm -f -- "$qdir/.dead.${_xboss_entry_pid}.${_xboss_entry_start}.pid" \
            "$qdir/.dead.${_xboss_entry_pid}.${_xboss_entry_start}.tmc" 2>/dev/null || true
        return 0
    fi
    if _xboss_entry_exited_past_grace "$qdir" "$_xboss_entry_pid" "$_xboss_entry_start" \
        "$_xboss_entry_data_dir" "$_xboss_entry_player_pid" "$_xboss_entry_player_start" "$_xboss_entry_min_epoch"; then
        if _xboss_remove_holder_if_matches "$qdir" "$_xboss_entry_pid" "$_xboss_entry_start"; then
            _xboss_stale_holder="${_xboss_entry_note:-pid-$_xboss_entry_pid} (pid $_xboss_entry_pid, $_xboss_stale_reason)"
        fi
        rm -f -- "$qdir/.dead.${_xboss_entry_pid}.${_xboss_entry_start}.pid" \
            "$qdir/.dead.${_xboss_entry_pid}.${_xboss_entry_start}.tmc" 2>/dev/null || true
        return 0
    fi
    _xboss_current_holder=${_xboss_entry_note:-pid-$_xboss_entry_pid}
}

xboss_hold_drop_ticket() {
    if [[ -n ${_XBOSS_HOLD_TICKET:-} ]]; then
        rm -f -- "$_XBOSS_HOLD_TICKET" 2>/dev/null || true
        _XBOSS_HOLD_TICKET=""
    fi
}

xboss_hold_cleanup() {
    if [[ ${_XBOSS_SLEEP_PID:-} =~ ^[1-9][0-9]*$ ]]; then
        kill "$_XBOSS_SLEEP_PID" 2>/dev/null || true
        _XBOSS_SLEEP_PID=""
    fi
    xboss_hold_drop_ticket
    if [[ -n ${_XBOSS_HOLD_QDIR:-} && -n ${_XBOSS_HOLD_PID:-} ]]; then
        rm -f -- "$_XBOSS_HOLD_QDIR/.tmp.${_XBOSS_HOLD_PID}" "$_XBOSS_HOLD_QDIR/.holder.tmp.${_XBOSS_HOLD_PID}" \
            "$_XBOSS_HOLD_QDIR/.dead.${_XBOSS_HOLD_PID}.${_XBOSS_HOLD_START:-0}.pid" \
            "$_XBOSS_HOLD_QDIR/.dead.${_XBOSS_HOLD_PID}.${_XBOSS_HOLD_START:-0}.tmc" 2>/dev/null || true
    fi
    if [[ -n ${_XBOSS_HOLD_HOLDER_FILE:-} && -f $_XBOSS_HOLD_HOLDER_FILE && -n ${_XBOSS_HOLD_QDIR:-} ]]; then
        _xboss_remove_holder_if_matches "$_XBOSS_HOLD_QDIR" "${_XBOSS_HOLD_PID:-}" "${_XBOSS_HOLD_START:-}" || true
    fi
    _XBOSS_HOLD_HOLDER_FILE=""
    _XBOSS_HOLD_ACQUIRED=""
}

xboss_hold_release() {
    xboss_hold_cleanup
    exec 7>&- || true
}

_xboss_scan_queue() {
    local qdir=$1 my_ticket=$2
    local f live=0 saved_nullglob=0 saved_lc_all
    local -a files=()
    shopt -q nullglob && saved_nullglob=1
    shopt -s nullglob
    saved_lc_all=${LC_ALL-__UNSET__}
    LC_ALL=C
    files=("$qdir"/[0-9]-*)
    if [[ $saved_lc_all == __UNSET__ ]]; then
        unset LC_ALL
    else
        LC_ALL=$saved_lc_all
    fi
    _xboss_my_pos=0
    _xboss_first_note=""
    for f in "${files[@]}"; do
        [[ -f $f ]] || continue
        if ! _xboss_parse_entry "$f"; then
            [[ $f == "$my_ticket" ]] || rm -f -- "$f" 2>/dev/null || true
            continue
        fi
        if [[ $f != "$my_ticket" ]]; then
            if ! _xboss_pid_alive "$_xboss_entry_pid" "$_xboss_entry_start" || \
                _xboss_entry_exited_past_grace "$qdir" "$_xboss_entry_pid" "$_xboss_entry_start" \
                    "$_xboss_entry_data_dir" "$_xboss_entry_player_pid" "$_xboss_entry_player_start" "$_xboss_entry_min_epoch"; then
                rm -f -- "$f" "$qdir/.dead.${_xboss_entry_pid}.${_xboss_entry_start}.pid" \
                    "$qdir/.dead.${_xboss_entry_pid}.${_xboss_entry_start}.tmc" 2>/dev/null || true
                continue
            fi
        fi
        live=$((live + 1))
        if (( live == 1 )); then
            _xboss_first_note=${_xboss_entry_note:-pid-$_xboss_entry_pid}
        fi
        if [[ $f == "$my_ticket" ]]; then
            _xboss_my_pos=$live
        fi
    done
    (( saved_nullglob )) || shopt -u nullglob
}

xboss_hold_acquire() {
    local priority=${1:-${FFXU_XBOSS_PRIORITY:-normal}}
    local note=${2:-${FFXU_XBOSS_NOTE:-}}
    local lockf=${FFXU_XBOSS_HOLD_LOCK:-$HOME/.ffxu-mp-hold.lock}
    local qdir=${FFXU_XBOSS_HOLD_QUEUE_DIR:-$HOME/.ffxu-mp-hold.q}
    local poll=${FFXU_XBOSS_HOLD_POLL:-2}
    local log_every=${FFXU_XBOSS_HOLD_LOG_EVERY:-5}
    local prio=1
    [[ $priority == release ]] && prio=0
    [[ $log_every =~ ^[1-9][0-9]*$ ]] || log_every=5

    _XBOSS_HOLD_PID=${BASHPID:-$$}
    if _xboss_pid_info "$_XBOSS_HOLD_PID"; then
        _XBOSS_HOLD_START=$_xboss_proc_start
    else
        _XBOSS_HOLD_START="0"
    fi
    _XBOSS_HOLD_QDIR=$qdir
    _XBOSS_HOLD_TICKET=""
    _XBOSS_HOLD_HOLDER_FILE=""
    _XBOSS_HOLD_ACQUIRED=""
    _XBOSS_SLEEP_PID=""
    _XBOSS_HOLD_DATA_DIR=${FFXU_XBOSS_HOLD_DATA_DIR:-}
    _XBOSS_HOLD_PLAYER_PID=${FFXU_XBOSS_HOLD_PLAYER_PID:-}
    _XBOSS_HOLD_PLAYER_START=""
    if [[ -n $_XBOSS_HOLD_PLAYER_PID ]] && _xboss_pid_info "$_XBOSS_HOLD_PLAYER_PID"; then
        _XBOSS_HOLD_PLAYER_START=$_xboss_proc_start
    fi

    note=${note//$'\n'/ }
    note=${note//$'\r'/ }
    [[ -n $note ]] || note="pid-$_XBOSS_HOLD_PID"
    _XBOSS_HOLD_NOTE=$note

    exec 7>"$lockf"
    local alone=0
    if xboss_mp_holds; then
        trap 'xboss_hold_release' EXIT
        trap 'xboss_hold_release; exit 129' HUP
        trap 'xboss_hold_release; exit 130' INT
        trap 'xboss_hold_release; exit 143' TERM

        _xboss_take_ticket "$qdir" "$prio" "$note"

        local waits=0 last_pos="" last_next="" stale_note="" last_stale="" ord next_label msg
        while :; do
            if ! xboss_mp_holds; then
                xboss_hold_drop_ticket
                break
            fi
            _xboss_scan_queue "$qdir" "$_XBOSS_HOLD_TICKET"
            if (( _xboss_my_pos == 0 )); then
                _xboss_take_ticket "$qdir" "$prio" "$note"
                continue
            fi
            _xboss_read_holder "$qdir"
            if [[ -n $_xboss_stale_holder ]]; then
                stale_note=$_xboss_stale_holder
            elif [[ -n $_xboss_current_holder ]]; then
                stale_note=""
            fi
            if (( _xboss_my_pos == 1 )) && flock -n -x 7; then
                alone=1
                _xboss_write_holder "$qdir" "$note"
                xboss_hold_drop_ticket
                break
            fi
            if ! xboss_mp_holds; then
                xboss_hold_drop_ticket
                break
            fi
            next_label=$_xboss_first_note
            if (( waits == 0 || waits % log_every == 0 )) || [[ $_xboss_my_pos != "$last_pos" || $next_label != "$last_next" || $stale_note != "$last_stale" ]]; then
                ord=$(_xboss_ordinal "$_xboss_my_pos")
                if (( _xboss_my_pos == 1 )); then
                    if [[ -n $_xboss_current_holder ]]; then
                        msg="ffx-multiplayer holds x-boss: one FFXU player at a time; you are $ord in line (next: $next_label; running: $_xboss_current_holder)"
                    elif [[ -n $stale_note ]]; then
                        msg="ffx-multiplayer holds x-boss: one FFXU player at a time; you are $ord in line (next: $next_label; stuck holder skipped: $stale_note, kernel flock still held)"
                    else
                        msg="ffx-multiplayer holds x-boss: one FFXU player at a time; you are $ord in line (next: $next_label)"
                    fi
                else
                    msg="ffx-multiplayer holds x-boss: one FFXU player at a time; you are $ord in line (next: $next_label)"
                fi
                _xboss_log_stderr "$msg"
                last_pos=$_xboss_my_pos
                last_next=$next_label
                last_stale=$stale_note
            fi
            waits=$((waits + 1))
            sleep "$poll" 7>&- &
            _XBOSS_SLEEP_PID=$!
            wait "$_XBOSS_SLEEP_PID" 2>/dev/null || true
            _XBOSS_SLEEP_PID=""
        done
    fi
    (( alone )) || flock -s 7
}
