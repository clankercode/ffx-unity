# shellcheck shell=bash
# FIFO ticket queue with release priority for x-boss's ffx-multiplayer hold.
# Sourced by tools/xleft.sh on x-boss and directly by tools/tests/test_xboss_hold_queue.sh.
#
# While the newest HOLDS/RELEASED line in ffx-multiplayer's queue file is a HOLDS, at most one FFXU player runs on
# x-boss at a time. Every player holds ~/.ffxu-mp-hold.lock (fd 7, until it exits):
# - Outside a HOLDS: no ticket is taken and the queue dir is untouched; the player takes flock -s 7 (shared).
# - Under a HOLDS: a waiter takes a monotonic ticket in ~/.ffxu-mp-hold.q/ named <prio>-<10-digit-seq> (0- for
#   FFXU_XBOSS_PRIORITY=release, 1- for others) under a short flock on .counter.lock, containing "<pid> <start> <note>".
#   The lowest live ticket (PID alive, non-zombie, same /proc start time) takes flock -n -x 7 (exclusive, so it still
#   waits for any player that started before the hold), records itself as .holder, and drops its ticket. Dead tickets
#   are skipped and removed; EXIT/HUP/INT/TERM traps remove our ticket and holder record. If RELEASED lands while
#   waiting, the waiter drops its ticket and falls back to flock -s 7.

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

_xboss_take_ticket() {
    local qdir=$1 prio=$2 note=$3
    local cfd seq ticket tmp
    mkdir -p -- "$qdir"
    exec {cfd}>"$qdir/.counter.lock"
    flock -x "$cfd"
    seq=0
    if [[ -f $qdir/.counter ]]; then
        IFS= read -r seq < "$qdir/.counter" || true
    fi
    [[ $seq =~ ^[0-9]+$ ]] || seq=0
    seq=$((seq + 1))
    printf '%s\n' "$seq" > "$qdir/.counter"
    printf -v ticket '%s/%d-%010d' "$qdir" "$prio" "$seq"
    tmp="$qdir/.tmp.${_XBOSS_HOLD_PID}"
    printf '%s %s %s\n' "$_XBOSS_HOLD_PID" "$_XBOSS_HOLD_START" "$note" > "$tmp"
    mv -f -- "$tmp" "$ticket"
    flock -u "$cfd"
    exec {cfd}>&-
    _XBOSS_HOLD_TICKET=$ticket
}

_xboss_write_holder() {
    local qdir=$1 note=$2 tmp
    tmp="$qdir/.holder.tmp.${_XBOSS_HOLD_PID}"
    printf '%s %s %s\n' "$_XBOSS_HOLD_PID" "$_XBOSS_HOLD_START" "$note" > "$tmp"
    mv -f -- "$tmp" "$qdir/.holder"
    _XBOSS_HOLD_HOLDER_FILE="$qdir/.holder"
}

_xboss_read_holder() {
    local qdir=$1 hpid="" hstart="" hnote=""
    _xboss_current_holder=""
    [[ -f $qdir/.holder ]] || return 0
    if ! { IFS=' ' read -r hpid hstart hnote < "$qdir/.holder"; } 2>/dev/null; then
        return 0
    fi
    if _xboss_pid_alive "$hpid" "$hstart"; then
        _xboss_current_holder=${hnote:-pid-$hpid}
    else
        rm -f -- "$qdir/.holder" 2>/dev/null || true
    fi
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
        rm -f -- "$_XBOSS_HOLD_QDIR/.tmp.${_XBOSS_HOLD_PID}" "$_XBOSS_HOLD_QDIR/.holder.tmp.${_XBOSS_HOLD_PID}" 2>/dev/null || true
    fi
    if [[ -n ${_XBOSS_HOLD_HOLDER_FILE:-} && -f $_XBOSS_HOLD_HOLDER_FILE ]]; then
        local hpid="" hstart="" hnote=""
        if { IFS=' ' read -r hpid hstart hnote < "$_XBOSS_HOLD_HOLDER_FILE"; } 2>/dev/null; then
            if [[ $hpid == "${_XBOSS_HOLD_PID:-}" && $hstart == "${_XBOSS_HOLD_START:-}" ]]; then
                rm -f -- "$_XBOSS_HOLD_HOLDER_FILE" 2>/dev/null || true
            fi
        fi
    fi
    _XBOSS_HOLD_HOLDER_FILE=""
}

xboss_hold_release() {
    xboss_hold_cleanup
    exec 7>&- 2>/dev/null || true
}

_xboss_scan_queue() {
    local qdir=$1 my_ticket=$2
    local f tpid tstart tnote live=0 saved_nullglob=0 saved_lc_all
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
        tpid="" tstart="" tnote=""
        if ! { IFS=' ' read -r tpid tstart tnote < "$f"; } 2>/dev/null; then
            [[ $f == "$my_ticket" ]] || rm -f -- "$f" 2>/dev/null || true
            continue
        fi
        if [[ $f != "$my_ticket" ]] && ! _xboss_pid_alive "$tpid" "$tstart"; then
            rm -f -- "$f" 2>/dev/null || true
            continue
        fi
        live=$((live + 1))
        if (( live == 1 )); then
            _xboss_first_note=${tnote:-pid-$tpid}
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
    _XBOSS_SLEEP_PID=""

    note=${note//$'\n'/ }
    note=${note//$'\r'/ }
    [[ -n $note ]] || note="pid-$_XBOSS_HOLD_PID"

    exec 7>"$lockf"
    local alone=0
    if xboss_mp_holds; then
        trap 'xboss_hold_cleanup' EXIT
        trap 'xboss_hold_cleanup; exit 129' HUP
        trap 'xboss_hold_cleanup; exit 130' INT
        trap 'xboss_hold_cleanup; exit 143' TERM

        _xboss_take_ticket "$qdir" "$prio" "$note"

        local waits=0 last_pos="" last_next="" ord next_label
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
            if (( waits == 0 || waits % log_every == 0 )) || [[ $_xboss_my_pos != "$last_pos" || $next_label != "$last_next" ]]; then
                ord=$(_xboss_ordinal "$_xboss_my_pos")
                if (( _xboss_my_pos == 1 )); then
                    _xboss_read_holder "$qdir"
                    if [[ -n $_xboss_current_holder ]]; then
                        printf 'ffx-multiplayer holds x-boss: one FFXU player at a time; you are %s in line (next: %s; running: %s)\n' \
                            "$ord" "$next_label" "$_xboss_current_holder" >&2
                    else
                        printf 'ffx-multiplayer holds x-boss: one FFXU player at a time; you are %s in line (next: %s)\n' \
                            "$ord" "$next_label" >&2
                    fi
                else
                    printf 'ffx-multiplayer holds x-boss: one FFXU player at a time; you are %s in line (next: %s)\n' \
                        "$ord" "$next_label" >&2
                fi
                last_pos=$_xboss_my_pos
                last_next=$next_label
            fi
            waits=$((waits + 1))
            sleep "$poll" &
            _XBOSS_SLEEP_PID=$!
            wait "$_XBOSS_SLEEP_PID" 2>/dev/null || true
            _XBOSS_SLEEP_PID=""
        done
    fi
    (( alone )) || flock -s 7
}
