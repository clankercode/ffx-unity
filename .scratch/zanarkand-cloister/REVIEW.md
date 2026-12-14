land with follow-ups
reviewed head b16bd74b7

# B321 zanarkand-cloister — review

Reviewed from code and logs only; no image was opened. The lane reported `b66eafc9c`. The branch is now `b16bd74b7`: the
lane's code, one review fix (`3aef671c0`), a second pass (`9d39da22a` docs, `8ceccbc2c` a self-test flag) and four clean
merges of `ffxu-dev` (through `3f093c006`; no conflict). The first review, at `2a263d2a4`, held the landing on one risk:
after the skip and a win over Spectral Keeper, a run that pressed nothing stayed at story 2780. This pass answers it.

## Summary

- **The post-boss "stall" is the game waiting for the player, not the skip.** After Spectral Keeper the lift scene fades
  to black and opens the battle results, and it goes on only when the player confirms. Runs that pressed nothing sat at
  story 2780 for up to 400 s. The run that pressed Confirm reached room 318 and story 2785, then 2790. No write is
  missing, so the skip is unchanged.
- The change is right (first review, unchanged). The Zanarkand skip now stops in the boss room `dome0200` (room 317,
  entrance 0, story 2775), where the game's own script starts Spectral Keeper. I checked the sequence against my own
  disassembly of `dome0100`, `dome0700`, `dome0200`, `dome0300` and `ffx battle list`: all five claims in the report hold.
- No regression found in the other five cloisters, the prize, "Play it myself", or the revisit rule. The three live runs
  the prompt asks for PASS, and the Zanarkand logs show the battle at room 317.
- One defect, fixed in the first review (`3aef671c0`): the three new self-test flags read a mistyped value as "no check".
- One correction to the first review. It said RESEARCH.md has two wrong statements. That was my error: the file is right
  and is left as it is.
- Follow-ups, none blocking: a self-test needs `--cloister-menu-confirm` to play on after `--battle-win`; no save
  between the skip and the boss; the fallback cuts without a fade-out; one citation I could not verify.

## The post-boss wait (F4 of the first review)

**What happens after the win.**

1. `dome0200 w11 e2` writes story 2780 and jumps back into the trial room (320, entrance 1).
2. `dome0700 w33 e1` takes its story-2780 branch and requests the lift scene `w33 e2`. Its first part runs the lift and
   then does `CT_0241_ret(0); FadeOut(120); WaitFrames(120); pushc c12; Native_MenuOpen (0x401d); FadeOut(1); ...;
   story = 2785; Native_MapJump(318, 0)`.
3. `c12` is 1073807616 = `0x40010100`. Mode `0x10000` is the menu's "battle end" mode, which `TkMenuMainOpenMode` puts
   in slot `0x11`: the battle results (ffx-rust `docs/formats/menu.md`; FFXU's `FieldMenuBackdrop.cs` names that slot
   "the battle results"). `Native_MenuOpen` holds the field until that menu is closed.

So the game fades out, shows the results of the Spectral Keeper fight, and continues from Confirm. It is the game's own
scene. None of this lane's code is in it.

**Runs.** All from developer save 98: the skip line, `--battle-win`, then a linger with no other input unless said.

| Linger after the forced win | What the log shows |
|---|---|
| 150 s, 240 s, 300 s, 400 s, no input | `linger: room 317->320 story 2775->2780 ctrl=False`, then no change. The 240 s and 300 s runs also say where the script stands: `ffxu atel stall: ctrl=0 worker=33 entry=2 level=1 ... opcode=0x58 operand=0x401d`, worker 33 (`w33`) inside `Native_MenuOpen`. From the 300 s run on, a small Lua mod I loaded logs `menu_open kind=main` with `map=320 key=dome07 menu=true control=false` |
| 150 s, no input, `--tutorial-skip=on` | The same. The results are not a tutorial |
| 90 s, Cancel once a second | `game menu slots 0x0->0x20000`, and the slot stays open to the end. The results want Confirm |
| 90 s, Confirm once a second | `game menu slots 0x0->0x20000 ... after 0 confirm tap(s)`, then `0x20000->0x0 ... after 3 confirm tap(s)` and `menu_close kind=main`, then `linger: room 320->318 story 2780->2785 ctrl=False` and `linger: room 318->318 story 2785->2790 ctrl=False`. Self-test PASS |

`0x20000` is bit 17, slot `0x11`. The last row ran twice with the same lines, before and after the last merge of
`ffxu-dev`.

**The control (the lead's step 1).** A real solve from the same save could not be run: `--selftest-cloister-manual` has
no Zanarkand site, and there is no developer save at story 2775 (trial solved). Three facts stand in. I did not see a
real solve run.

1. The room does not depend on the path. `dome0700 w37` runs when the trial room loads, and it branches on the story
   only. At 2780 entry `e0` requests `w9 e12` and sets `v8 = 6`; entry `e1` takes its 2780-to-2870 branch, switches
   trigger 42 on, and then sets `v15 = v16 = v17 = v19 = v9 = 0`. A skip and a real solve arrive with the same story, so
   the room is set the same way.
2. The results belong to the fight, and both paths win the fight the same way.
3. `dome0200` reads nothing but the story (first review, "The sequence").

So I expect a real solve to wait at the same results screen.

**Input from the room (the lead's step 2).** No walking was needed. Control stays with the script (`ctrl=False` through
the scene), the lift runs by itself, and Confirm at the results is all a player gives. That reaches 2785 and room 318.

**The state diff (the lead's step 3).** It was for the case where the skip path stalls and the real path does not. The
skip path does not stall, and point 1 above finds no missing write. Nothing was changed in the skip and no native test
was added.

**Not checked.** I did not look at the screen, so how the results look is for the owner check. I did not note which page
of the results each of the three taps left.

## New in this pass: `--cloister-menu-confirm` (`8ceccbc2c`)

A flag for the linger. It logs the game's open menu slots each time they change (`game menu slots 0x0->0x20000`) and
presses Confirm about once a second while a menu slot or the Sphere Grid is open, which is what a player does at the
results. Without it a linger after `--battle-win` at Zanarkand ends at story 2780, as the game means it to.
Test: EditMode `MenuConfirmTapIsDueOnlyWhileAGameMenuOrTheGridIsOpen`. `docs/dev-tools.md` documents the flag and the
Bevelle save (follow-up 8).

## Findings of the first review (unchanged)

**F1, fixed in `3aef671c0`: the new flags did not refuse nonsense values.** `--cloister-expect-room`,
`--cloister-max-story` and `--cloister-expect-battle` were read with `GameSettings.Int(name, 0)`, which gives 0 for
anything that is not a number; 0 and negative numbers meant "no check". So `--cloister-expect-room=31x`, an empty shell
variable or `=0` switched the check off and the run still PASSed. `CloisterSelfTest.TryReadCheck` now reads each flag
once in `Awake`: absent is still "no check", and anything else that is not a whole number of at least 1 fails the run
from its first update and names the flag. Test: EditMode
`CheckFlagsRefuseValuesThatWouldOtherwisePassAsNoCheck`. The older `--cloister-expect-story` keeps its lenient reading;
it is outside this lane.

**F2, no change needed: the flags only add checks.** Without the three flags, `VerifyAndFinish` keeps every check it
had. Values that contradict each other always FAIL. With `--cloister-expect-battle=S` the run FAILs with "expected
battle did not start within S s", or with "left expected target before battle started" if the room or the story bound is
left first. The overall timeout grows by S, so the wait is never cut short by the older timeout.

**F3, no change needed: the sequence is as the report says.** See "The sequence" below.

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
  `TkSetEventJump`. Nothing in `dome0200` depends on them: every Zanarkand run below lands, plays the intro and starts
  the battle. The picture cuts instead of fading (follow-up 4).
- The save sphere: a real solve switches on the trial room's sphere at 2775; a skip never gives control in 320 at 2775
  (follow-up 3).

**Stall path and non-stall path:** both end in (317, 0, 2775) with fade bytes (0, 15). Non-stall: once the story reaches
2775, step 1 requests `w42 e4`, the game's own door. Stall: `TkSetEventJump(317, 0)` plus the story write. Only the
transition differs. In practice only the stall path runs: with the puzzle unsolved `v15` is 0, `w39 e46` takes its other
branch, the story stays 2767, and the fallback fires after 8 s of game time plus 1 s. Every Zanarkand run of mine logs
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

No native file changed in this pass (`git diff --stat 2a263d2a4 HEAD -- native` is empty), so the native checks of the
first review stand.

First review, all at `ad5ffb6ef` (the fix plus `ffxu-dev` through `4e72b12e0`):

| Check | Result |
|---|---|
| `tools/native.sh clippy` | clean, no warnings |
| `tools/native.sh test linux` | OK, 408 s, "0 game-gated tests skipped"; 731 passed, 0 failed, 4 ignored over all crates; all 25 `cloister::tests` ok |
| `tools/native.sh build linux`, `install-unity` | OK, "built at ad5ffb6ef" |
| `tools/unity.sh check` | "FFXU compile ok" |
| `tools/unity.sh test EditMode` with the prompt's filter | 30 passed, 0 failed, 0 skipped (29 before my test) |
| `tools/unity.sh build linux64` | "Succeeded (0 errors)" |

This pass, at `b16bd74b7`, after the last merge of `ffxu-dev`. Each step fails on its own.

| Check | Result |
|---|---|
| `free -g` | 37 GB available |
| `tools/unity.sh check` | "FFXU compile ok" |
| `tools/unity.sh test EditMode Cloister` | 15 passed, 0 failed, 0 skipped |
| `tools/unity.sh build linux64` | "Succeeded (0 errors)" |
| `tools/xleft.sh --host x-left sync` | "Player synced to x-left:/data/shared/ffxu-runs/zanarkand-cloister-review/player (b16bd74b7)" |

The same chain also passed before that merge, at `9d39da22a` plus the new flag before it was committed (EditMode 15 of 15).

## Live runs

Windowed on x-left, 1280x720, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/zanarkand-cloister-review`, developer saves only.
No picture was taken or read. Every run exited 0, and `tools/log-scan.py` found 0 exception or error lines in each.

Skip line: `--devsave=98 --selftest-cloister=skip --cloister-walk=320 --cloister-expect-room=317 --cloister-expect-story=2775
--cloister-max-story=2779 --cloister-expect-battle=60`.

First review, player `3aef671c0`. Arguments after `--mute --assume-focus`.

| Run | Arguments | Result |
|---|---|---|
| Zanarkand skip | the skip line | PASS, 160 s. `skip ok: room 320->317 story 2767->2775 bits 0x1f fallback=True result='Trial skipped' speed=1.00; battle started room=317 story=2775 level=/map/dome/dome02/ monsters=[b20:52000/52000]` |
| Zanarkand prize | the skip line with `--selftest-cloister=prize` | PASS, 167 s. `prize ok: room 320->317 story 2767->2775 bits 0x1f->0x3f roomFlag=True fallback=True result='Prize taken: Magistral Rod · Trial skipped' speed=1.00; battle started room=317 story=2775 level=/map/dome/dome02/ monsters=[b20:52000/52000]` |
| Bevelle skip, the other cloister | `--devsave=71 --selftest-cloister=skip --cloister-walk=306 --cloister-expect-room=226` | PASS, 92 s. `skip ok: room 306->226 story 2135->2135 bits 0x0f fallback=False result='Trial skipped' speed=1.00` |

This pass, the post-boss runs in the table under "The post-boss wait", all with the skip line and `--battle-win`:

| Runs | Player |
|---|---|
| No input (150 s of the first review, 400 s); no input 240 s; no input 300 s; `--tutorial-skip=on` 150 s | `3aef671c0` |
| Cancel once a second, 90 s; Confirm once a second, 90 s | `9d39da22a` plus the new flag before it was committed |
| Confirm once a second, 90 s | `b16bd74b7`: PASS, 134 s, rc 0 |

"The log must show the battle at room 317" holds for both Zanarkand runs of the first review and for every post-boss
run. The Bevelle run cannot show it: that skip has no battle, and it needs developer save 71.

Logs, all under the git-ignored `.scratch/zanarkand-cloister/review/`: `live/logs/` (first review, five player logs) and
`stall/logs/` (this pass, eight player logs, the chain scripts and the mod).

## Follow-ups

1. **Owner check: press Confirm at the results after Spectral Keeper.** After the win the game waits at the battle
   results, as after any boss. A player who skips, wins and does not press Confirm stays there. The wording below now
   says so.
2. **A self-test that plays on after `--battle-win` at Zanarkand needs `--cloister-menu-confirm`.** A bare
   `--cloister-linger` ends at story 2780, which is the game waiting, not a fault. `docs/dev-tools.md` says so.
3. **No save between the skip and Spectral Keeper.** A real solve switches on the trial room's save sphere (`w9`) at
   2775, before the door. A skip lands in the boss room, whose script starts the pre-battle scene on entry, so the
   player meets the boss with the save they had before choosing Skip. The report notes it. Players can save at
   `dome0100`'s sphere right outside the cloister, or anywhere before choosing Skip. If the owner wants a save offered,
   the skip could instead leave the party in the trial room at 2775 with the sphere on; that is the owner's call.
4. **The fallback cuts to the boss room without a fade-out.** The game's door fades; the tail calls only
   `TkSetEventJump`. Every stall tail has worked this way since B139. A short fade-out before the jump would make it
   gentle.
5. **Withdrawn: "RESEARCH.md has two wrong statements".** The first review said `w37 e0` sets `v8 = 5` and `w37 e1`
   enables trigger 42 at 2767. I had read the branches the wrong way round. At 2767 `dome0700 w37 e0` falls to the
   branch that sets `v8 = 0`, and `w37 e1` takes its last branch, which switches trigger 42 off and sets `v15 = 0`. The
   branches that pass `1` are 2775, 2780 to 2870, and 2875 and later. RESEARCH.md (scratch file, not in git) is right
   and was not changed.
6. **`docs/upstream/ffx-wasm-cloister-skip.md` section 5** cites `ffx-wasm` commit `6488439` in
   `runtime/web/games/ffx.js`. I found no `ffx-wasm` checkout on this machine, so I could not verify it.
7. **A PASS with `--cloister-expect-battle` logs the level and the monsters but does not check them.**
   `--cloister-expect-room` pins the room, which is enough for now.
8. **Done: Bevelle's save.** `docs/dev-tools.md` now says that Bevelle's skip needs developer save 71
   (`--devsave=71 --selftest-cloister=skip --cloister-walk=306 --cloister-expect-room=226`, room `306->226`, no
   battle). Save 98 is Zanarkand's (`9d39da22a`).

**Owner check (from the report, with the results screen added, for the lead to add):** try in build NNN: enter the
Zanarkand Cloister of Trials (`dome07`, from `dome01` at story 2767) and choose "Skip it" or "Skip it + Destruction
Sphere". Confirm you land in `dome02` (story 2775) and fight Spectral Keeper (with Magistral Rod granted for "+
Destruction Sphere"), not the Chamber of the Fayth. After you win, the lift scene starts, the screen fades to black and
the battle results appear: press Confirm until they close, and confirm the scene goes on to the Chamber of the Fayth
without the cloister skip being offered again.

## Cleanup

`tools/xleft.sh --host x-left clean --all`, with `FFXU_XLEFT_DIR` set to the review folder, removed 377 MB;
`--host x-boss clean --all` had nothing to remove. The local player build and `.scratch/xleft` are deleted. No owner save
and nothing from `~/.config/unity3d/` was used. Kept, all under the git-ignored `.scratch/zanarkand-cloister/review/`:
`disasm/` (my four disassemblies and the battle list), `logs/`, `logs-b/` and `logs-c/` (check logs), `live/` (first
review runs), and `stall/` (this pass: `logs/` with the eight player logs, the chain scripts and the mod).

## A mistake of mine in this pass

Two runs (15:04 and 15:19) were meant to test Cancel taps but ran the older player. My chain synced without
`FFXU_XLEFT_DIR`, so the new player went to `/data/shared/ffxu-runs/zanarkand-cloister/` on x-left, the folder a lane
gets by default, which my sync created. Both runs showed none of the new log lines. I first drew two wrong inferences from
that, then found the cause, fixed the chain and checked the player on the box before the next run. Both runs are
discarded. I removed that folder (187 MB, all of it mine), and the review folder after the last run.
