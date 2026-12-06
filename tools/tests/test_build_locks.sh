#!/usr/bin/env bash
# Unit test for tools/shared.sh's slot logging and holder reporting. Uses a temporary git checkout, so it never
# takes (or reports) the machine's real build locks.
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
mkdir -p "$tmp/repo/.scratch"
git -C "$tmp/repo" init -q
cat > "$tmp/hold.sh" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
root=$1
cd "$root"
. "$repo/tools/shared.sh"
FFXU_LOCK_COMMAND='hold.sh fixture'
export FFXU_LOCK_COMMAND
take_build_lock
take_unity_lock
printf 'held\n' > "$tmp/held"
# A second caller must queue behind both slot kinds and see this process in the waiting message.
sleep "${HOLD_SECONDS:-4}"
EOF
chmod +x "$tmp/hold.sh"
cat > "$tmp/wait.sh" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
root=$1
cd "$root"
. "$repo/tools/shared.sh"
take_build_lock
take_unity_lock
printf 'got both\n'
EOF
chmod +x "$tmp/wait.sh"
export repo tmp FFXU_BUILD_LOCK_LOG="$tmp/build-lock.log" FFXU_BUILD_SLOTS=1
"$tmp/hold.sh" "$tmp/repo" > "$tmp/holder.out" 2>&1 &
holder=$!
for _ in $(seq 1 100); do [[ -f $tmp/held ]] && break; sleep 0.05; done
[[ -f $tmp/held ]] || { echo 'holder did not acquire the locks'; cat "$tmp/holder.out"; exit 1; }
start=$SECONDS
"$tmp/wait.sh" "$tmp/repo" > "$tmp/waiter.out" 2>&1 &
waiter=$!
wait "$holder"
wait "$waiter"
(( SECONDS - start >= 2 )) || { echo 'waiter did not wait for the holder'; exit 1; }
grep -q 'current holders:' "$tmp/waiter.out" || { echo 'no holder report:'; cat "$tmp/waiter.out"; exit 1; }
grep -q "$tmp/repo" "$tmp/waiter.out" || { echo 'holder worktree missing:'; cat "$tmp/waiter.out"; exit 1; }
grep -q 'hold.sh fixture' "$tmp/waiter.out" || { echo 'holder command missing:'; cat "$tmp/waiter.out"; exit 1; }
grep -q 'build.lock' "$tmp/build-lock.log"
grep -q $'\tqueued\tbuild.lock\t' "$tmp/build-lock.log"
grep -q $'\tacquired\tbuild.lock\t' "$tmp/build-lock.log"
grep -q $'\treleased\tbuild.lock\t' "$tmp/build-lock.log"
grep -q $'\tacquired\tunity.lock\t' "$tmp/build-lock.log"
grep -q $'\treleased\tunity.lock\t' "$tmp/build-lock.log"
[[ $(grep -c $'\tacquired\tbuild.lock\t' "$tmp/build-lock.log") == 2 ]]

# A filtered (small) job goes before an ordinary job that already queued. Both wait for the holder; when it ends,
# the ordinary job holds back for the small ticket, then takes the slot after the small job.
cat > "$tmp/order.sh" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
root=$1 mode=$2 order=$3
cd "$root"
. "$repo/tools/shared.sh"
take_build_lock "$mode"
printf '%s\n' "${mode#--}" >> "$order"
sleep 0.3
EOF
chmod +x "$tmp/order.sh"
rm -f "$tmp/held" "$tmp/order"
HOLD_SECONDS=4 "$tmp/hold.sh" "$tmp/repo" > "$tmp/holder2.out" 2>&1 &
holder=$!
for _ in $(seq 1 100); do [[ -f $tmp/held ]] && break; sleep 0.05; done
[[ -f $tmp/held ]]
"$tmp/order.sh" "$tmp/repo" --normal "$tmp/order" > "$tmp/normal.out" 2>&1 &
normal=$!
sleep 0.3
"$tmp/order.sh" "$tmp/repo" --small "$tmp/order" > "$tmp/small.out" 2>&1 &
small=$!
wait "$holder"; wait "$normal"; wait "$small"
mapfile -t order < "$tmp/order"
[[ ${order[0]:-} == small && ${order[1]:-} == normal ]] || { echo "small job did not go first: ${order[*]}"; exit 1; }
printf 'build lock test: PASS\n'