land with follow-ups
reviewed head 2a263d2a4

# B321 zanarkand-cloister — review

Reviewed from code and logs only; no image was opened. The lane reported `b66eafc9c`. The branch is now `2a263d2a4`: the
lane's code, one review fix (`3aef671c0`), and three clean merges of `ffxu-dev` (through `c1af1aafc`; no conflict).

## Summary

- The change is right. The Zanarkand skip now stops in the boss room `dome0200` (room 317, entrance 0, story 2775), where
  the game's own script starts Spectral Keeper. I checked the sequence against my own disassembly of `dome0100`,
  `dome0700`, `dome0200`, `dome0300` and `ffx battle list`: all five claims in the report hold.
- No regression found in the other five cloisters, the prize, "Play it myself", or the revisit rule. The three live runs
  the prompt asks for PASS, and both Zanarkand logs show the battle at room 317.
- One defect, fixed in `3aef671c0`: the three new self-test flags read a mistyped value as "no check", so a typo could
  pass a run without checking anything.
- **One risk, found in an extra run:** after the skip and a forced win over Spectral Keeper, the game goes back to the
  trial room at story 2780, and the scene that should take the party on to the Chamber of the Fayth never finished (two
  runs). It is the game's own scene, not this lane's code, but this lane is the first to send skipping players into it.
  See F4 and follow-up 1.
- Other follow-ups, none blocking: no save between the skip and the boss; the fallback cuts without a fade-out; two
  wrong statements in RESEARCH.md; one citation I could not verify.

## Findings and fixes

### F1 (fixed, `3aef671c0`): the new flags did not refuse nonsense values

`--cloister-expect-room`, `--cloister-max-story` and `--cloister-expect-battle` were read with `GameSettings.Int(name, 0)`,
which gives 0 for anything that is not a number; 0 and negative numbers meant "no check". So `--cloister-expect-room=31x`,
an empty shell variable (`--cloister-expect-battle=`) or `=0` switched the check off and the run still PASSed. A run could
not fail wrongly, and PASS without the flags was unchanged, but a mistyped check passed silently, which is the one thing
these flags exist to prevent.

Fix: `CloisterSelfTest.TryReadCheck` reads each flag once in `Awake`. Absent is still "no check". A value that is not a
whole number of at least 1 fails the run from its first update and names the flag
(`--cloister-expect-battle=sixty: expected a whole number of at least 1`).
Test: EditMode `CheckFlagsRefuseValuesThatWouldOtherwisePassAsNoCheck`. `docs/dev-tools.md` now says so.
The older `--cloister-expect-story` keeps its lenient reading; it is outside this lane.

### F2 (no change needed): the flags only add checks

Without the three flags, `VerifyAndFinish` keeps every check it had. Values that contradict each other always FAIL.
With `--cloister-expect-battle=S` the run FAILs with "expected battle did not start within S s", or with "left expected
target before battle started" if the room or the story bound is left first. The overall timeout grows by S, so the wait is
never cut short by the older timeout.

### F3 (no change needed): the sequence is as the report says

See "The sequence" below.

### F4 (not this lane's code; needs a look): the scene after the boss did not finish in my runs

After the forced win, `dome0200 w11 e2` did what the script says: story 2780 and a jump back into the trial room
(320, entrance 1). The room loaded and `dome0700 w33 e1` took its story-2780 branch (music 159, its two actors loaded),
which then requests the lift scene `w33 e2`. In both runs the story then stayed at 2780 until the run ended. The runs
played on for 150 s and for 400 s, each counted from the start of the battle. Nothing else was logged in that time, and
`log-scan` is clean.

Why, I could not find out. `w33 e2` first waits on `w84 e5`, which waits on a map animation (`FpRunMode2`,
`MapSpriteWaitEnd`) and on `w28 e6` and `w27 e6`. A wait for input my runs did not give, or something the forced win left
behind, is possible too: the runs used `--battle-win`, confirm plain messages only and never choose.

Why it matters. The scene is the game's own and the lane does not touch it. `w37 e0` sets the room's state from the story
(I checked that in detail at 2767; it also branches on 2775 and 2780), so I expect the same state at 2780 after a skip as
after a real solve, though I did not compare the variables at 2780. Before this lane the skip jumped past the boss and this
scene, so the lane is the first thing that sends skipping players into it. If it is a real stall, a player who skips and
wins is stuck at 2780.

What would settle it. One run from this branch with the skip, a win and a play-on, watching the screen or using the atel
tools to see what `w33 e2` waits on. The command is the extra run in the table below. If it stalls, that is a lane of its
own; it does not change what this lane does.

## The sequence, checked myself (read-only)

`ffx script disasm` of `do/dome0100`, `dome0700`, `dome0200`, `dome0300` and `ffx battle list`, with the `ffx` binary from
the main tree's build directory. Output kept in `.scratch/zanarkand-cloister/review/disasm/`.

| Claim | What the scripts show |
|---|---|
| `w39 e46` sets 2775 | `dome0700 w39 e46` (and `e47`) test local `v15 == 6`. Then `v15 = 7`, `v8 = 6`, trigger 54 off, save sphere on (`reqe0 w9 e11`), `w38 e12`/`e13`, and **story = 2775**. Otherwise it only resets puzzle locals: no story write. |
| `w42 e4` maps to 317 at 2775 | `dome0700 w42 e4`: if story is 2775, control off, Tidus walks (`w0 e10`, `w0 e11`), trigger 43 off, `SetMapFadeFrames(15)`, `SetMapFadeType(0)`, **`Native_MapChange(317, 0)`**. |
| `w11 e2` starts battle 517 | `dome0200 w11 e1` (story is 2775) requests `w11 e2`: cutscene, `SetBattleEndStatus(1281, 0, 20)`, **`Native_7002_BtlLabelExe(0x02050000, 1)`**. `ffx battle list`: field `517 dome02`, formation `dome02_00`: `m129` Spectral Keeper and `m146` Circle. |
| The win writes 2780 and returns to 320 | After the battle, `dome0200 w11 e2` writes **story = 2780**, sets the fade to (0, 0) and calls `Native_MapJump(320, 1)`. |
| `w33 e2` writes 2785 and goes to 318 | `dome0700 w33 e1` (story is 2780) runs `e2`: lift scene, **story = 2785**, `Native_MapJump(318, 0)`. `dome0300 w12 e1` then writes 2790. |

The story numbers that appear in these four scripts are 2766, 2767, 2775, 2780, 2785, 2790 and 2795; there is no other.

**Is 2775 at map 317 entrance 0 what a real solve leaves?** It is the state after the door. A solve leaves the player in
room 320 at story 2775; walking through `w42` then makes exactly (317, entrance 0, 2775). `dome0200` reads nothing else:
its init entry `w11 e0` fades out and drops control, its main entry `w11 e1` starts `w11 e2` at once when the story is
2775, and `w11 e2` loads its own party models and camera. The fight starts without a step, as after a real solve.

**Writes a real walk makes that the tail skips:**

- `w39 e46`'s room state (`v15`, `v8`, triggers, the save sphere `w9`): worker state of `dome0700`, dropped by the map
  change. Its one lasting write is story 2775, which the tail makes.
- `w42 e4`'s control drop, walk and trigger 43: room-local or transient.
- Fade bytes: `w42 e4` sets (type 0, frames 15). They are already (0, 15) when the tail runs, because the entry into
  320 from `dome0100` (`w26 e4`) set them and no entry that runs before the tail writes them (`w39` and `w37` do not).
  The landing is the same.
- The fade-out and the jump context that `Native_MapChange` (`AtelSetEventJump2`) adds: the tail calls only
  `TkSetEventJump`. Nothing in `dome0200` depends on them: every Zanarkand run below lands, plays the intro and starts the
  battle. The picture cuts instead of fading (follow-up 3).
- The save sphere: a real solve switches on the trial room's sphere at 2775; a skip never gives control in 320 at 2775
  (follow-up 2).

**Stall path and non-stall path:** both end in (317, 0, 2775) with fade bytes (0, 15). Non-stall: once the story reaches
2775, step 1 requests `w42 e4`, the game's own door. Stall: `TkSetEventJump(317, 0)` plus the story write. Only the
transition differs. In practice only the stall path runs: with the puzzle unsolved `v15` is 0, `w39 e46` takes its other
branch, the story stays 2767, and the fallback fires after 8 s of game time plus 1 s. All three of my Zanarkand runs log
`fallback=True`.

## No regressions

- **Other five cloisters.** The lane's diff in `cloister.rs` touches only the Zanarkand comment, step 1 and the tail.
  The five rows are unchanged, and `room_table_has_all_six_cloisters_and_exact_steps` pins them.
- **Prize once.** The chest step (`w32 e2`, bit 0x20, Magistral Rod) and its settle gate are not in the diff.
  `zanarkand_steps_enter_boss_room_317_and_preserve_prize` runs both choices. My prize run logs bits `0x1f->0x3f` and
  "Prize taken: Magistral Rod · Trial skipped".
- **"Play it myself".** No code for it is in the diff.
- **Revisit at 2775 or later.** `unfinished_trial()` is false from 2775 (`all_six_cloisters_entry_state_table`: 2775,
  2780 and 2785 are all false), so no offer.

## Checks

All at `ad5ffb6ef` (the fix plus `ffxu-dev` through `4e72b12e0`). The last merge, to `2a263d2a4`, came after them and
brought three lane documents only.

| Check | Result |
|---|---|
| `tools/native.sh clippy` | clean, no warnings |
| `tools/native.sh test linux` | OK, 408 s, "0 game-gated tests skipped"; 731 passed, 0 failed, 4 ignored over all crates; all 25 `cloister::tests` ok |
| `tools/native.sh build linux`, `install-unity` | OK, "built at ad5ffb6ef" |
| `tools/unity.sh check` | "FFXU compile ok" |
| `tools/unity.sh test EditMode` with the prompt's filter | 30 passed, 0 failed, 0 skipped (29 before my test) |
| `tools/unity.sh build linux64` | "Succeeded (0 errors)" |
| `tools/xleft.sh --host x-left sync` | "Player synced to x-left:/data/shared/ffxu-runs/zanarkand-cloister-review/player (3aef671c0)" |

The same chain also passed at `699b93ba4` (the lane's code plus `ffxu-dev` `8bf9733d1`, EditMode 29 of 29) and at
`29279be2d`/`3aef671c0` before the second merge. There clippy and the native tests started 3 minutes before the fix commit;
the fix touches no native file, and the native build and install that followed report `built at 3aef671c0`.

The player for the live runs was built and synced at `3aef671c0`. From there to `ad5ffb6ef` only `ffxu-dev`'s own landed
lanes changed code: `sensor.rs`, one header and two other self-tests.

## Live runs

Windowed on x-left, 1280x720, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/zanarkand-cloister-review`, player `3aef671c0`,
developer saves only. No picture was taken or read. Every run exited 0, and `tools/log-scan.py` found 0 exception or
error lines in each.

Skip line: `--devsave=98 --selftest-cloister=skip --cloister-walk=320 --cloister-expect-room=317 --cloister-expect-story=2775
--cloister-max-story=2779 --cloister-expect-battle=60`.

| Run | Arguments (after `--mute --assume-focus`) | Result |
|---|---|---|
| Zanarkand skip | the skip line | PASS, 160 s. `skip ok: room 320->317 story 2767->2775 bits 0x1f fallback=True result='Trial skipped' speed=1.00; battle started room=317 story=2775 level=/map/dome/dome02/ monsters=[b20:52000/52000]` |
| Zanarkand prize | the skip line with `--selftest-cloister=prize` | PASS, 167 s. `prize ok: room 320->317 story 2767->2775 bits 0x1f->0x3f roomFlag=True fallback=True result='Prize taken: Magistral Rod · Trial skipped' speed=1.00; battle started room=317 story=2775 level=/map/dome/dome02/ monsters=[b20:52000/52000]` |
| Bevelle skip, the other cloister | `--devsave=71 --selftest-cloister=skip --cloister-walk=306 --cloister-expect-room=226` | PASS, 92 s. `skip ok: room 306->226 story 2135->2135 bits 0x0f fallback=False result='Trial skipped' speed=1.00` |
| Extra: skip, boss won, 150 s more | the skip line with `--battle-win --cloister-linger=150` | Self-test PASS, 267 s. `battle-win: battle 1 ended cleanly at update 1034 map 317`; `linger: room 317->320 story 2775->2780 ctrl=False`; `after linger: room 320 story 2780`. See F4. |
| Extra: skip, boss won, 400 s more | the skip line with `--battle-win --cloister-linger=400` | Self-test PASS, under 560 s. Same lines, ending `after linger: room 320 story 2780`. See F4. |

"The log must show the battle at room 317" holds for both Zanarkand runs. The Bevelle run cannot show it: that skip has
no battle, and it needs developer save 71.

Logs: `.scratch/zanarkand-cloister/review/live/logs/` (five player logs).

## Follow-ups

1. **Look at this first: the scene after Spectral Keeper (F4).** Until someone has played past the boss from this branch,
   the owner check below may end in a trial room that does not go on. If it does, a player who skips and wins is stuck at
   2780, where before this lane they were carried past.
2. **No save between the skip and Spectral Keeper.** A real solve switches on the trial room's save sphere (`w9`) at 2775,
   before the door. A skip lands in the boss room, whose script starts the pre-battle scene on entry, so the player meets
   the boss with the save they had before choosing Skip. The report notes it. Players can save at `dome0100`'s sphere right
   outside the cloister, or anywhere before choosing Skip. If the owner wants a save offered, the skip could instead leave
   the party in the trial room at 2775 with the sphere on; that is the owner's call.
3. **The fallback cuts to the boss room without a fade-out.** The game's door fades; the tail calls only `TkSetEventJump`.
   Every stall tail has worked this way since B139. A short fade-out before the jump would make it gentle.
4. **RESEARCH.md has two wrong statements** (scratch file, not in git; the comment above `ZANARKAND_STEPS` is accurate).
   It says `dome0700 w37 e1` disables trigger `w42` at 2767: the script enables it there (`WorkerTriggerSetActive 42 1` in
   three story branches; it is switched off only above 2875). It says `w37 e0` sets `v8 = 0` at 2767: the script sets
   `v8 = 5` and `v24 = 0`.
5. **`docs/upstream/ffx-wasm-cloister-skip.md` section 5** cites `ffx-wasm` commit `6488439` in
   `runtime/web/games/ffx.js`. I found no `ffx-wasm` checkout on this machine, so I could not verify it.
6. **A PASS with `--cloister-expect-battle` logs the level and the monsters but does not check them.**
   `--cloister-expect-room` pins the room, which is enough for now.
7. **"All on developer save 98" cannot hold for another cloister.** Bevelle's skip needs `--devsave=71`, as in the report.

**Owner check (from the report, for the lead to add):** try in build NNN: enter the Zanarkand Cloister of Trials
(`dome07`, from `dome01` at story 2767) and choose "Skip it" or "Skip it + Destruction Sphere". Confirm you land in
`dome02` (story 2775) and fight Spectral Keeper (with Magistral Rod granted for "+ Destruction Sphere"), not the Chamber
of the Fayth. After beating Spectral Keeper, confirm the lift scene plays into the Chamber of the Fayth without the
cloister skip being offered again.

## Cleanup

`tools/xleft.sh --host x-left clean --all` removed 414 MB; `--host x-boss clean --all` had nothing to remove. The local
player build (`.build/player`, 187 MB) and `.scratch/xleft` are deleted. No owner save and nothing from
`~/.config/unity3d/` was used. Kept, all under the git-ignored `.scratch/zanarkand-cloister/review/`: `disasm/` (my four
disassemblies and the battle list), `logs/`, `logs-b/` and `logs-c/` (check logs), and `live/` (run outputs, the five
player logs and the run script).
