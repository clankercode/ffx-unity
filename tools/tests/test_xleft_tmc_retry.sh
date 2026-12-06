#!/usr/bin/env bash
# Unit test for xleft.sh's tmc launch retry. tmc exits 75 with "another <profile> launch is in progress" when its
# launch.lock is held (tmc's profile_launch_lock); the retry must wait briefly and then use the successful launch.
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
# The function lives inside the remote heredoc, so its dollars are escaped in the source.
eval "$(sed -n '/^tmc_launch_retry()/,/^}/p' "$repo/tools/xleft.sh" | sed 's/\\\$/$/g')"
tmc_calls=0
tmc() {
    tmc_calls=$((tmc_calls + 1))
    if (( tmc_calls == 1 )); then
        echo 'another FFX Unity launch is in progress; retry later' >&2
        return 75
    fi
    return 0
}
sleep() { :; }
status=0
tmc_launch_retry tmc launch --game ffxu || status=$?
[[ $status == 0 ]]
[[ $tmc_calls == 2 ]]
printf 'xleft tmc retry test: PASS\n'