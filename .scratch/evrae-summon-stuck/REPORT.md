ready 86af31248

# B434 evrae-summon-stuck

## Cause
`ms_exchange_chr` (exchange.rs:514) starts motion 3 with a wait (:571, `+0xdf2`=1). system_01 handler 3 (hiku15 overrides none) walks, waits until `GetTargetDist(1)` ≤ 12, then 0x7000 clears `+0xdf2`. On the deck the walk ends 31.9 short, so damage_end.rs:524 never ends the command.
`--summon-trace` at Evrae: `u339: a1 cmd 3 … move 0/0 adj 0 … df2 1` never changes, and the run FAILs at 240 updates. kami00: `u436 … df2 0` → `u437: a8 cmd 3` (the aeon).

## Fixes
- c5fd28ed5: a hook on MsGetTargetDist (0x007a9a40) answers 0 when the asker's walk has ended, it still holds `+0xdf2` with command 3, and the distance has not shrunk for 60 updates. The script's own tail then runs. It applies to every stage; `--no-summon-wait` turns it off.
- 86af31248: a load during a busy battle sets END_KIND 5 at the frame boundary, 3 s after the first leave, but only if the soft-reset checks pass (process.rs:135). END_KIND 6 is not used: it posts WM_CLOSE (m5main_init.rs:454). After 1 s the loading screen says what the load waits on, and Cancel drops the load.

Not greyed out: hiku15_00 disables only Escape (0x3003) and Flee (0x3018), never Summon.

## Tests that failed first
- native: 4 summon_wait tests, then 2 force_end tests (`logs/native-test-failfirst*.log`)
- EditMode: `ABattleThatStaysBusyIsEndedAfterTheBoundNotAbandoned` and `TheLoadingScreenSaysWhatTheLoadWaitsOn`

## Census
0x7000 is called only in system_01, cdsp02_00 and cdsp07_00. The fix fires only when a held walk ends short; the normal summon logs no `summon-wait`.

## Checks (HEAD)
- clippy: ok
- native: 913/0/2
- unity check: ok
- EditMode filter: 448/445/0/3

## Live runs (`.scratch/xleft/`)
- Evrae before: 062821 FAIL, the aeon is never drawn
- Evrae after: 075202 PASS, drawn u450; log line `summon-wait … 31.89`
- kami00: 075207 PASS u506; no summon-wait line
- Load stuck, before (`--no-summon-wait --load-no-force-end`): 075307 FAIL, "The battle did not end"
- Load stuck, after: 075312 PASS, hiku00 in 6.1 s; the notes show "Waiting for the battle…" then "…stuck: ending it…"
- Quit to title: 075522 PASS, titl02 in 7.0 s

## Lua-first
Not Lua-shaped: this is a native hook and core load route.

## Left in .scratch
- `scripts/`: game-derived dumps, never commit
- `logs/`, `*.sh`, `*.pid`
- xleft logs
Both boxes are cleaned and /tmp is cleared.
