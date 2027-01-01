#!/usr/bin/env bash
# The web client over a relay on this machine: with itself, or in a room with one live FFXU (lane mp-crossimpl-test-rig).
#
#   export FFXU_TEST_RELAY_BIN=FILE     ffx-multiplayer-server
#   export FFXU_TEST_WEB_MP_DIR=DIR     the web client's ffx-mp folder, the one with session.mjs
#   tools/tests/mp_cross_smoke.sh                        two web peers: room, Poses, marks, chat, a duel up to both Readies
#   tools/tests/mp_cross_smoke.sh --with-ffxu [OPTIONS]  one FFXU player makes a room, and the web client joins it: this is
#                                        tools/mp-pair.sh --bot with OPTIONS (--host, --player, --timeout...). With --duel they
#                                        fight two duels, each side challenging once. With --room coop or --room fiends FFXU
#                                        shares a battle there, and the web client plays its part of it
#   tools/tests/mp_cross_smoke.sh --web-host [OPTIONS]   the web client makes a room and stays, for an FFXU player to join
#                                        (--duel accept|challenge|off, --mode 1-4, --name N, --model N, --for SECONDS)
#   tools/tests/mp_cross_smoke.sh --relay-only           only the relay, until Ctrl-C: for tools/mp-pair.sh --relay URL
#
# The web client is AGPL: it runs as a program of its own (tools/tests/mp_cross_peer.mjs, Node 22 or later) from the
# folder the variable names, and nothing of it is in this repository. The relay listens on a free port of 127.0.0.1 and
# ends with the script; no other relay is ever dialled. Ctrl-C, TERM and HUP end all that it started before it goes: with
# --with-ffxu that can take a minute, since the player is asked to quit. Exit: 0 PASS, 1 FAIL, 2 wrong use. Logs: .scratch/mp-cross/.
set -euo pipefail
here=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
# shellcheck source=../mp-pair.sh
source "$here/../mp-pair.sh" # $root, free_port, wait_port, end_pid
usage() { sed -n '2,18p' "$here/mp_cross_smoke.sh" | sed 's/^# \{0,1\}//' >&2; exit 2; }
die() { printf 'mp_cross_smoke: %s\n' "$*" >&2; exit 2; }

mode=smoke
case ${1:-} in
    '') ;;
    --with-ffxu|--web-host|--relay-only) mode=${1#--}; shift ;;
    *) usage ;;
esac
[[ $mode == with-ffxu || $mode == web-host || $# == 0 ]] || usage
server=${FFXU_TEST_RELAY_BIN:-}
[[ -n $server ]] || die "set FFXU_TEST_RELAY_BIN to the relay program (ffx-multiplayer-server)"
[[ -f $server && -x $server ]] || die "FFXU_TEST_RELAY_BIN is no program: $server"
if [[ $mode != relay-only ]]; then
    node=${FFXU_TEST_NODE:-node}
    command -v "$node" > /dev/null || die "Node 22 or later is needed (FFXU_TEST_NODE names another one)"
    # (WebSocket is there without a flag from 22 on)
    "$node" -e 'process.exit(typeof WebSocket === "function" ? 0 : 1)' || die "this Node has no WebSocket: 22 or later is needed"
    [[ -n ${FFXU_TEST_WEB_MP_DIR:-} ]] || die "set FFXU_TEST_WEB_MP_DIR to the web client's ffx-mp folder"
    [[ -f $FFXU_TEST_WEB_MP_DIR/session.mjs ]] || die "FFXU_TEST_WEB_MP_DIR has no session.mjs: $FFXU_TEST_WEB_MP_DIR"
    FFXU_TEST_WEB_MP_DIR=$(cd -- "$FFXU_TEST_WEB_MP_DIR" && pwd); export FFXU_TEST_WEB_MP_DIR
fi

out=$root/.scratch/mp-cross/$(date +%Y%m%d-%H%M%S)-$$
mkdir -p "$out"
status=0

# Whatever ends this script ends what it started, the last first. (By the shell's own list: a PID kept in a variable is not
# there yet for a signal that comes right after the start.) tools/mp-pair.sh gets its TERM and then all the time it needs: it
# ends its player on the box, and a KILL would leave that there. It is a TERM after Ctrl-C too: bash has what it starts in the
# background ignore INT.
stop() {
    local pid
    trap '' INT TERM HUP
    for pid in $(jobs -p | tac); do
        if [[ $mode == with-ffxu ]]; then kill -TERM "$pid" 2> /dev/null || true; wait "$pid" 2> /dev/null || true
        else end_pid "$pid"; fi
    done
    rm -rf -- "$out/bin"
}
trap stop EXIT
trap 'exit 130' INT; trap 'exit 143' TERM; trap 'exit 129' HUP

if [[ $mode == with-ffxu ]]; then
    # tools/mp-pair.sh does the rest: it takes the relay and its bot from one folder, and here the bot is the web client
    mkdir "$out/bin"
    ln -s "$(cd -- "$(dirname -- "$server")" && pwd)/$(basename -- "$server")" "$out/bin/ffx-multiplayer-server"
    printf '#!/usr/bin/env bash\nexec %q %q bot "$@"\n' "$(command -v "$node")" "$here/mp_cross_peer.mjs" > "$out/bin/ffxmp-bot"
    chmod +x "$out/bin/ffxmp-bot"
    exec {log}> >(exec tee -i "$out/mp-pair.log") # (-i: a Ctrl-C is not its end, or the last lines would be lost)
    tee=$!
    FFXU_MP_BIN=$out/bin "$root/tools/mp-pair.sh" --bot "$@" >&"$log" 2>&1 {log}>&- &
    pair=$!
    exec {log}>&-
    wait "$pair" || status=$?
    wait "$tee" || true # the log is whole
    run=$(sed -n 's/.*mp-pair --bot.*, logs in //p' "$out/mp-pair.log" | head -n 1)
    [[ -n $run ]] || exit "$status" # refused before it began
    "$node" "$here/mp_cross_peer.mjs" judge "$run/bot.jsonl" PairA | tee "$out/judge.txt" || status=1
    echo "mp_cross_smoke: logs in $out and $run"
    exit "$status"
fi

port=$(free_port)
"$server" --bind "127.0.0.1:$port" --handover > "$out/relay.log" 2>&1 &
relay=$!
wait_port "$port" "$relay" || { echo "FAIL: the relay did not start ($out/relay.log)"; exit 1; }
url=ws://127.0.0.1:$port/ffxmp
echo "mp_cross_smoke: relay pid $relay at $url, logs in $out"
case $mode in
    smoke) "$node" "$here/mp_cross_peer.mjs" smoke --relay "$url" > "$out/smoke.log" 2>&1 &
        peer=$!
        wait "$peer" || status=1
        cat "$out/smoke.log" ;;
    web-host) "$node" "$here/mp_cross_peer.mjs" host --relay "$url" "$@" > >(exec tee -i "$out/web-host.jsonl") 2>&1 &
        peer=$!
        wait "$peer" || status=$? ;;
    relay-only) echo "mp_cross_smoke: tools/mp-pair.sh --bot --relay $url   (Ctrl-C ends the relay)"
        wait "$relay" || status=$? ;;
esac
exit "$status"
