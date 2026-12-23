#!/usr/bin/env bash
# Runs the EditMode network tests (lane B595, mod API 56) against a relay on this machine.
#   FFXU_TEST_RELAY_BIN=/path/to/ffx-multiplayer-server tools/tests/net_relay_tests.sh ["<EditMode filter>"]
#   ... tools/tests/net_relay_tests.sh --player      (instead: --selftest-net in the player last synced to local-box, over
#                                                     tcp, ws and a refused wss; this must run on local-box itself)
# It starts the relay on a free loopback port, and a TLS peer with a self-signed certificate that the client must
# refuse, runs the filter with their ports in the environment, and stops both by their own PIDs. Nothing leaves the
# machine. Without the relay program the relay tests skip themselves, so this script is the only way they run.
set -euo pipefail
root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
: "${FFXU_TEST_RELAY_BIN:?set FFXU_TEST_RELAY_BIN to the relay program (ffx-multiplayer-server)}"
[[ -x $FFXU_TEST_RELAY_BIN ]] || { echo "net_relay_tests: not a program: $FFXU_TEST_RELAY_BIN" >&2; exit 2; }
filter=${1:-ModNet}
mkdir -p "$root/.scratch"
dir=$(mktemp -d "$root/.scratch/net-relay.XXXXXXXX")
relay='' tls=''
stop() {
    local pid
    for pid in $relay $tls; do kill "$pid" 2>/dev/null || true; wait "$pid" 2>/dev/null || true; done
    rm -f "$dir/key.pem" "$dir/cert.pem"
}
trap stop EXIT
free_port() { python3 -I -c 'import socket; s = socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1])'; }
wait_port() {
    local i
    for i in $(seq 100); do
        kill -0 "$2" 2>/dev/null || return 1
        python3 -I -c 'import socket, sys; socket.create_connection(("127.0.0.1", int(sys.argv[1])), 1).close()' "$1" 2>/dev/null && return 0
        sleep 0.1
    done
    return 1
}
port=$(free_port)
"$FFXU_TEST_RELAY_BIN" --bind "127.0.0.1:$port" --handover --motd "test relay" > "$dir/relay.log" 2>&1 &
relay=$!
wait_port "$port" "$relay" || { echo "net_relay_tests: the relay did not start: $dir/relay.log" >&2; exit 1; }
openssl req -x509 -newkey rsa:2048 -nodes -keyout "$dir/key.pem" -out "$dir/cert.pem" -days 2 -subj /CN=127.0.0.1 \
    -addext 'subjectAltName=IP:127.0.0.1' 2> "$dir/openssl.log"
tls_port=$(free_port)
python3 -I - "$tls_port" "$dir/cert.pem" "$dir/key.pem" > "$dir/tls.log" 2>&1 <<'PY' &
import socket, ssl, sys
context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
context.load_cert_chain(sys.argv[2], sys.argv[3])
server = socket.create_server(("127.0.0.1", int(sys.argv[1])))
while True:
    peer, _ = server.accept()
    try:
        peer.settimeout(5)
        with context.wrap_socket(peer, server_side=True) as s:
            print("handshake done; client sent", s.recv(4096)[:16], flush=True)
    except OSError as e:
        print("handshake refused:", e, flush=True)
PY
tls=$!
wait_port "$tls_port" "$tls" || { echo "net_relay_tests: the TLS peer did not start: $dir/tls.log" >&2; exit 1; }
echo "net_relay_tests: relay pid $relay on 127.0.0.1:$port, TLS peer pid $tls on 127.0.0.1:$tls_port, logs in $dir"
# the relay's own protocol vectors, beside its build unless named
vectors=${FFXU_TEST_RELAY_VECTORS:-$(dirname -- "$FFXU_TEST_RELAY_BIN")/../../docs/proto2-vectors.json}
[[ -f $vectors ]] || { echo "net_relay_tests: no protocol vectors ($vectors): that test skips"; vectors=''; }
status=0
if [[ $filter == --player ]]; then
    for run in "--selftest-net --net-relay=tcp://127.0.0.1:$port" "--selftest-net --net-relay=ws://127.0.0.1:$port/ffxmp" \
        "--selftest-net=refused --net-relay=wss://127.0.0.1:$tls_port/ffxmp"; do
        one=0
        # shellcheck disable=SC2086  # two words on purpose
        "$root/tools/test-box.sh (not published)" --host local-box run --headless --timeout 240 -- $run --allow-network-mods --mods --mute || one=$?
        echo "net_relay_tests: player exit $one for $run"
        (( one == 0 )) || status=1
    done
    echo "net_relay_tests: players exit $status"
    exit "$status"
fi
FFXU_TEST_RELAY_BIN=$FFXU_TEST_RELAY_BIN FFXU_TEST_RELAY_PORT=$port FFXU_TEST_TLS_PORT=$tls_port \
    FFXU_TEST_RELAY_VECTORS=$vectors \
    "$root/tools/unity.sh" test EditMode "$filter" || status=$?
echo "net_relay_tests: EditMode exit $status"
exit "$status"
