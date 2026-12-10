#!/usr/bin/env bash
# Unit test for tools/repeat-run.sh (lane B212): the verdicts are counted from the player logs, not the exit codes.
# The runner is a stub (FFXU_XLEFT) that answers like tools/xleft.sh run (a "Log: PATH" line and a log), so no box
# is used. The script is copied into a temporary checkout: it keeps its logs under that checkout's .scratch/repeat.
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
mkdir -p "$tmp/repo/tools"
cp "$repo/tools/repeat-run.sh" "$tmp/repo/tools/"

cat > "$tmp/xleft.sh" <<'EOF'
#!/usr/bin/env bash
# Each call plays the next line of $REPEAT_STUB/script: pass, fail, none (no verdict line), bare (a PASS line but no
# build line), refuse (no player started), each with an exit code after a colon (0 unless given; a fail exits 1). It
# records its arguments and writes the log it reports, on the player built from $REPEAT_STUB_SHA (9223792d).
set -euo pipefail
n=$(cat "$REPEAT_STUB/count")
echo $((n + 1)) > "$REPEAT_STUB/count"
spec=$(sed -n "$((n + 1))p" "$REPEAT_STUB/script")
printf '%s\n' "$*" >> "$REPEAT_STUB/args"
what=${spec%%:*}
code=${spec#*:}
if [[ $code == "$spec" ]]; then code=0; [[ $what != fail ]] || code=1; fi
log="$REPEAT_STUB/run-$n.log"
case $what in
    pass|fail|none) printf 'ffx: build 119 (`%s`, dev)\n' "$REPEAT_STUB_SHA" > "$log" ;;
    bare) : > "$log" ;;
    refuse) echo 'stub: the box cannot be reached' >&2; exit 255 ;;
    *) printf 'stub: unknown step %s\n' "$spec" >&2; exit 99 ;;
esac
case $what in
    pass|bare) printf 'x\nffx selftest: PASS (selftest-movie: natural ok)\n' >> "$log" ;;
    fail)
        printf 'ffx: focus lost at frame 9 (Application.isFocused False)\n' >> "$log"
        printf 'ffx: focus gained at frame 11 (a key was pressed in the window)\n' >> "$log"
        printf 'ffx selftest: FAIL (selftest-movie: the Esc menu did not open (route OpenMenu))\n' >> "$log"
        ;;
    none) : >> "$log" ;;
esac
printf 'Log: %s\n' "$log"
printf 'run notes\n' >&2
exit "$code"
EOF
chmod +x "$tmp/xleft.sh"

play() { # play NAME SCRIPT ARGS...: runs the copied script on the stub, returns its exit code
    local name=$1 script=$2
    shift 2
    mkdir -p "$tmp/stub-$name"
    printf '%s\n' 0 > "$tmp/stub-$name/count"
    printf '%s\n' "$script" > "$tmp/stub-$name/script"
    set +e
    FFXU_XLEFT="$tmp/xleft.sh" REPEAT_STUB="$tmp/stub-$name" REPEAT_STUB_SHA="${REPEAT_SHA:-9223792d}" \
        "$tmp/repo/tools/repeat-run.sh" "$@" > "$tmp/$name.out" 2> "$tmp/$name.err"
    local status=$?
    set -e
    return "$status"
}
fail() { printf 'FAIL: %s\n' "$1" >&2; cat -- "$1" >&2 2>/dev/null; exit 1; }
has() { grep -qF -- "$2" "$1" || fail "$1 lacks: $2"; }
lacks() { ! grep -qF -- "$2" "$1" || fail "$1 has: $2"; }
player='player 119 (`9223792d`, dev)  ' # what each line says about the stub's player

# 1. Two passes and a failure: the failure's line, its focus counts and its exit code are listed; exit 1.
list=$tmp/repo/.scratch/repeat/mixed.txt
play mixed $'pass\npass\nfail' --name mixed --timeout 150 3 -- --audio --selftest-movie --devsave=22 && fail 'a failed run must exit 1'
has "$list" 'repeat mixed: 3 runs on x-left of: --audio --selftest-movie --devsave=22'
has "$list" "run-01  PASS  ${player}focus lost 0 gained 0  ffx selftest: PASS (selftest-movie: natural ok)"
lacks "$list" "run-01  PASS  ${player}focus lost 0 gained 0  ffx selftest: PASS (selftest-movie: natural ok) [exit"
has "$list" "run-03  FAIL  ${player}focus lost 1 gained 1  ffx selftest: FAIL (selftest-movie: the Esc menu did not open (route OpenMenu)) [exit 1]"
has "$list" 'repeat mixed: 3 runs, 2 passed, 1 failed'
has "$tmp/mixed.out" 'repeat mixed: 3 runs, 2 passed, 1 failed'
[[ -f $tmp/repo/.scratch/repeat/mixed/run-03.log && -f $tmp/repo/.scratch/repeat/mixed/run-03.stderr ]] || fail 'the run logs are kept'
[[ $(wc -l < "$tmp/stub-mixed/args") == 3 ]] || fail 'three runs were not played'
has "$tmp/stub-mixed/args" 'run --headless --timeout 150 -- --audio --selftest-movie --devsave=22'

# 2. A run with no verdict line (a crash, a timeout) counts as failed, with its exit code.
play quiet $'pass\nnone:124' --name quiet 2 -- --selftest && fail 'a run without a verdict must fail the batch'
has "$tmp/repo/.scratch/repeat/quiet.txt" "run-02  FAIL  ${player}focus lost 0 gained 0  no verdict line; the log is kept [exit 124]"
has "$tmp/repo/.scratch/repeat/quiet.txt" 'repeat quiet: 2 runs, 1 passed, 1 failed'

# 2b. A run that starts no player at all (no log reported) is failed and ends the batch.
play refused $'pass\nrefuse\npass' --name refused 3 -- --selftest && fail 'a run that started nothing must exit 1'
has "$tmp/repo/.scratch/repeat/refused.txt" "run-02  FAIL  player unknown  focus lost 0 gained 0  no verdict line [exit 255]"
has "$tmp/repo/.scratch/repeat/refused.txt" 'stopped after 2 of 3 runs: the last one started no player (its runner output: '
has "$tmp/repo/.scratch/repeat/refused.txt" 'repeat refused: 2 of 3 runs, 1 passed, 1 failed'
[[ $(wc -l < "$tmp/stub-refused/args") == 2 ]] || fail 'the batch went on after a run that started nothing'
[[ -s $tmp/repo/.scratch/repeat/refused/run-02.stderr ]] || fail 'the runner output of the stopped run is kept'

# 3. A PASS line with another exit code is counted as passed and shown with the code.
play odd $'pass:3\npass' --name odd 2 -- --selftest || fail 'a PASS verdict counts whatever the exit code'
has "$tmp/repo/.scratch/repeat/odd.txt" "run-01  PASS  ${player}focus lost 0 gained 0  ffx selftest: PASS (selftest-movie: natural ok) [exit 3]"
has "$tmp/repo/.scratch/repeat/odd.txt" 'repeat odd: 2 runs, 2 passed, 0 failed'

# 4. The options reach every run.
play opts $'pass\npass' --host x-boss --name opts --timeout 90 --gap 0 --fresh 2 -- a b || fail 'two passes must exit 0'
has "$tmp/stub-opts/args" '--host x-boss run --headless --fresh --timeout 90 -- a b'
[[ $(wc -l < "$tmp/stub-opts/args") == 2 ]] || fail 'two runs were not played'
has "$tmp/repo/.scratch/repeat/opts.txt" 'repeat opts: 2 runs on x-boss of: a b'
has "$tmp/repo/.scratch/repeat/opts.txt" 'each with an empty data folder (--fresh)'
has "$tmp/repo/.scratch/repeat/opts.txt" 'repeat opts: 2 runs, 2 passed, 0 failed'

# 4b. --windowed drops --headless (a check that needs sound).
play windowed $'pass' --name windowed --windowed 1 -- --audio --selftest || fail 'a pass must exit 0'
lacks "$tmp/stub-windowed/args" '--headless'
has "$tmp/stub-windowed/args" 'run --timeout 300 -- --audio --selftest'

# 5. A rerun of the same name starts from an empty list.
play again pass --name opts 1 -- c || fail 'a pass must exit 0'
lacks "$tmp/repo/.scratch/repeat/opts.txt" 'run-02'
[[ ! -e $tmp/repo/.scratch/repeat/opts/run-02.log ]] || fail 'the old run logs were not dropped'

# 6. Usage errors exit 2 without a run; --help prints the whole header.
play usage pass --name 'bad name' 1 -- a && fail 'a bad name is a usage error'
[[ $? == 2 ]] || fail 'usage exit is not 2'
play usage pass 0 -- a && fail 'zero runs is a usage error'
[[ $? == 2 ]] || fail 'usage exit is not 2'
play usage pass 3 --timeout 0 -- a && fail 'a zero timeout is a usage error'
[[ $? == 2 ]] || fail 'usage exit is not 2'
play usage pass 3 --player nothex -- a && fail 'a --player that is not a commit is a usage error'
[[ $? == 2 ]] || fail 'usage exit is not 2'
play usage pass 3 --nonsense 1 -- a && fail 'an unknown option is a usage error'
[[ $? == 2 ]] || fail 'usage exit is not 2'
play usage pass 3 --selftest a && fail 'a missing -- is a usage error'
[[ $? == 2 ]] || fail 'usage exit is not 2'
play usage pass 3 -- && fail 'no player arguments is a usage error'
[[ $? == 2 ]] || fail 'usage exit is not 2'
[[ ! -e $tmp/stub-usage/args ]] || fail 'a usage error ran something'
FFXU_XLEFT="$tmp/xleft.sh" "$tmp/repo/tools/repeat-run.sh" --help > "$tmp/help.out" 2>&1 || fail '--help must exit 0'
has "$tmp/help.out" 'repeat-run.sh [--host x-left|x-boss]'
has "$tmp/help.out" '2 for a usage error' # the header's last line, not a cut sentence
lacks "$tmp/help.out" 'set -euo pipefail'

# 7. --player: the batch is about one build (its first characters are enough).
play pinned pass --name pinned --player 9223 1 -- --selftest || fail 'the stub player is built from 9223792d: a pass must exit 0'
has "$tmp/repo/.scratch/repeat/pinned.txt" 'on the player built from 9223 (--player)'
has "$tmp/repo/.scratch/repeat/pinned.txt" "run-01  PASS  ${player}focus lost 0 gained 0  ffx selftest: PASS (selftest-movie: natural ok)"
# 7a. The commit's case does not matter (a hex prefix typed in capitals is the same commit).
play upper pass --name upper --player 9223792D 1 -- --selftest || fail 'an upper-case --player prefix must match the lower-case build line'
# 7b. Another player on the box: failed and shown, the batch ends.
REPEAT_SHA=deadbeef play other $'pass\npass\npass' --name other --player 9223792d 3 -- --selftest && fail 'a run on another player must fail the batch'
list=$tmp/repo/.scratch/repeat/other.txt
has "$list" "run-01  FAIL  player 119 (\`deadbeef\`, dev)  focus lost 0 gained 0  ffx selftest: PASS (selftest-movie: natural ok) [exit 0] [another player than --player 9223792d]"
has "$list" 'stopped after 1 of 3 runs: the box ran another player than --player 9223792d (119 (`deadbeef`, dev)); run tools/xleft.sh sync first'
has "$list" 'repeat other: 1 of 3 runs, 0 passed, 1 failed'
[[ $(wc -l < "$tmp/stub-other/args") == 1 ]] || fail 'the batch went on with another player'
# 7c. A log without a build line cannot prove the player.
REPEAT_SHA=deadbeef play bare $'bare' --name bare --player 9223792d 2 -- --selftest && fail 'a log without a build line must fail a --player batch'
has "$tmp/repo/.scratch/repeat/bare.txt" "run-01  FAIL  player unknown  focus lost 0 gained 0  ffx selftest: PASS (selftest-movie: natural ok) [exit 0] [another player than --player 9223792d]"
has "$tmp/repo/.scratch/repeat/bare.txt" 'stopped after 1 of 2 runs: the box ran another player than --player 9223792d (no build line in the log); run tools/xleft.sh sync first'
[[ $(wc -l < "$tmp/stub-bare/args") == 1 ]] || fail 'the batch went on without a build line'
# 7d. Without --player the same log passes and says the player is unknown.
play unknown $'bare\nbare' --name unknown 2 -- --selftest || fail 'without --player a missing build line is no failure'
has "$tmp/repo/.scratch/repeat/unknown.txt" "run-01  PASS  player unknown  focus lost 0 gained 0  ffx selftest: PASS (selftest-movie: natural ok)"

echo 'test_repeat_run: PASS (verdicts from the logs, no-verdict runs, a stopped batch, --player, exit codes, options, usage)'
