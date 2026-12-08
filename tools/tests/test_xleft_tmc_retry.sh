#!/usr/bin/env bash
# Unit test for xleft.sh's tmc launch retry. tmc exits 75 with "another <profile> launch is in progress" when its
# launch.lock is held (tmc's profile_launch_lock), and exits 1 with "every instance number in 40-49 is in use" when
# all of the profile's instances are taken. The retry must wait on both and then use the successful launch, and must
# not retry any other failure.
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
# The function lives inside the remote heredoc, so its dollars are escaped in the source.
eval "$(sed -n '/^tmc_launch_retry()/,/^}/p' "$repo/tools/xleft.sh" | sed 's/\\\$/$/g')"
sleep() { :; }

# 1. another launch in progress, then success
tmc_calls=0
tmc() {
    tmc_calls=$((tmc_calls + 1))
    if (( tmc_calls == 1 )); then
        echo 'another FFX Unity launch is in progress; retry later' >&2
        return 75
    fi
    return 0
}
status=0
tmc_launch_retry tmc launch --game ffxu 2>/dev/null || status=$?
[[ $status == 0 ]]
[[ $tmc_calls == 2 ]]

# 2. every instance taken twice, then success
tmc_calls=0
tmc() {
    tmc_calls=$((tmc_calls + 1))
    if (( tmc_calls <= 2 )); then
        echo 'launch --game ffxu: every instance number in 40-49 is in use' >&2
        return 1
    fi
    return 0
}
status=0
tmc_launch_retry tmc launch --game ffxu 2>/dev/null || status=$?
[[ $status == 0 ]]
[[ $tmc_calls == 3 ]]

# 3. any other exit 1 is the run's own failure: no retry
tmc_calls=0
tmc() {
    tmc_calls=$((tmc_calls + 1))
    echo 'EXITED with code 1' >&2
    return 1
}
status=0
tmc_launch_retry tmc launch --game ffxu 2>/dev/null || status=$?
[[ $status == 1 ]]
[[ $tmc_calls == 1 ]]

# 4. the run's stderr still reaches the caller
out=$(tmc_launch_retry tmc launch --game ffxu 2>&1) || true
[[ $out == *'EXITED with code 1'* ]]

printf 'xleft tmc retry test: PASS\n'
