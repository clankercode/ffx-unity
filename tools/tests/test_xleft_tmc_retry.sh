#!/usr/bin/env bash
# Unit test for xleft.sh's tmc launch retry. tmc exits 75 with "another <profile> launch is in progress" when its
# launch.lock is held (tmc's profile_launch_lock), and exits 1 with "every instance number in 40-49 is in use" when
# all of the profile's instances are taken. The retry must wait on both and then use the successful launch, must not
# retry any other failure, and must return 0 for a run that succeeds first time.
# tmc is stubbed by an external script, as on the boxes: a shell-function stub hides redirection bugs (2026-12-08: a
# process substitution's $! was set for a function but not for an external command, so every passing run exited 1).
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
# The function lives inside the remote heredoc, so its dollars are escaped in the source.
eval "$(sed -n '/^tmc_launch_retry()/,/^}/p' "$repo/tools/xleft.sh" | sed 's/\\\$/$/g')"
sleep() { :; }

dir=$(mktemp -d)
trap 'rm -rf "$dir"' EXIT
stub=$dir/tmc
# The stub's behaviour: $plan is one word per call (ok, busy, full, fail); calls are counted in $dir/calls.
cat > "$stub" <<'EOF'
#!/usr/bin/env bash
n=$(( $(cat "$STUB_DIR/calls" 2>/dev/null || echo 0) + 1 ))
echo "$n" > "$STUB_DIR/calls"
read -r -a plan <<< "$STUB_PLAN"
step=${plan[n-1]:-${plan[-1]}}
echo "tmc stdout line $n"
case $step in
    ok) exit 0 ;;
    busy) echo 'another FFX Unity launch is in progress; retry later' >&2; exit 75 ;;
    full) echo 'launch --game ffxu: every instance number in 40-49 is in use' >&2; exit 1 ;;
    fail) echo 'EXITED with code 1' >&2; exit 1 ;;
esac
EOF
chmod +x "$stub"
export STUB_DIR=$dir

run() {  # run <plan>: sets status, calls, out (stdout), errout (stderr)
    rm -f "$dir/calls"
    export STUB_PLAN=$1
    status=0
    tmc_launch_retry "$stub" launch --game ffxu > "$dir/out" 2> "$dir/err" || status=$?
    calls=$(cat "$dir/calls")
    out=$(cat "$dir/out")
    errout=$(cat "$dir/err")
}

# 0. a run that succeeds first time returns 0, once, and its stdout reaches the caller
run "ok"
[[ $status == 0 ]] || { echo "case 0: status $status"; exit 1; }
[[ $calls == 1 ]] || { echo "case 0: calls $calls"; exit 1; }
[[ $out == *'tmc stdout line 1'* ]] || { echo "case 0: stdout lost"; exit 1; }

# 1. another launch in progress, then success
run "busy ok"
[[ $status == 0 && $calls == 2 ]] || { echo "case 1: status $status calls $calls"; exit 1; }

# 2. every instance taken twice, then success
run "full full ok"
[[ $status == 0 && $calls == 3 ]] || { echo "case 2: status $status calls $calls"; exit 1; }

# 3. any other exit 1 is the run's own failure: no retry, and its stderr reaches the caller
run "fail"
[[ $status == 1 && $calls == 1 ]] || { echo "case 3: status $status calls $calls"; exit 1; }
[[ $errout == *'EXITED with code 1'* ]] || { echo "case 3: stderr lost"; exit 1; }

printf 'xleft tmc retry test: PASS\n'
