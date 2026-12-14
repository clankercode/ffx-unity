land with follow-ups
reviewed head 96dbf63a4 (code as of 9a3042006: lane e34132df8 = ready ad0d3cb51 + ffxu-dev 3f093c006, + 3 review
fixes; 96dbf63a4 itself is one README paragraph)

# B322 subtitle-skip-focus: independent review and fixes (glm-5.4)

## Findings

1. **A failed host kept the input hold: a real leak, fixed in 9368e713f.** `GameHost.Update` catches what the
   frame throws, the skip's tick included, and calls `Fail`; the host then never ticks again, so `PauseView` could
   not reach `SyncSkipInput`. With the window unfocused the game stayed told its window was active and the 30 fps
   cap stayed lifted until the window closed. Now `Fail` drops every hold (`GameHost.DropAutoInput`), and
   `StopGame` and `SuspendEditorGame` clear the hold with the game.
2. **`Poll`'s use of the gates had no test: fixed in 3594ba732.** The tests checked `GameInput.Gates`, the two
   answers, not `Poll`, which cannot run in EditMode (it calls the native game). The dangerous wiring, a player's
   key or pad going while the window is unfocused because FFXU is sending input, was untested. The keys' decision
   for a frame moved to `GameInput.KeyThisFrame` (behaviour unchanged) and has a test; `Poll`'s own wiring is
   pinned by a test that reads `Poll`'s source, as `EffectsWireTests` reads the shaders'.
3. **The lift log lines were untrue: fixed in 9a3042006.** `BackgroundPower` wrote "the unfocused frame limit is
   lifted until it stops" and "is over" for every skip: focused, hidden, with Full speed or an Unlimited cap, where
   nothing is lifted. The two lines are now written when `BackgroundPolicy.Lifted` really changes.
4. **Input safety, read end to end: right.** Only `GameInput` talks to the native game's input and only
   `TellGameFocus` calls `Game.SetFocus`. The player's gate is `focused && !captured && !pcCaptured && !holdAll`;
   FFXU's taps go when `focused || ffxuInput`. Unfocused, keys, WASD, mouse and pads are sent neutral in every
   state (field, battle, menus, name entry, minigames, the Esc menu): the gate has no state in it. The mouse and
   the pads are polled devices, which an unfocused window still reads, so their gate is the one that matters. The
   hold is a counted set, taken when a skip starts and given back by every path that ends it (`TickCutsceneSkip`
   syncs right after the skip's tick; `CancelSkip` after a stop, the chord again, Esc, the PC menu, the game
   stopping, the view's end). A second owner keeps the game told active; a focus loss under the hold does not
   release the game's held state (that waits for the hold to end; the player's own keys are neutral from `Poll`
   on); a refocus mid-skip changes nothing (told active either way). FFXU's hotkeys still need
   `GameHost.Focused`, so in an unfocused window the skip's Confirm is the only tap there is.
5. **Background power: hidden rules unchanged, the lift is returned.** `Plan`'s hidden branch is untouched (the
   10 Hz loop, one picture a second); `Lifted` is true only for an unfocused window, Save power, a cap above 0
   and FFXU sending input, and it ends with the input.
6. **Subtitles: right.** `SubtitleScale.Default` is 1.4 and `Unscaled` 1.0. `UserSettings.Load` moves a saved 1.0
   to 1.4 once (`SubtitleScaleVersion` 0 → 1): a new file starts at 1.4 with version 1; a file from before B282
   gets 1.4; an old 1.0 moves once; any other value stays; 100% picked afterwards stays (version 1);
   `--subtitle-scale=N` overrides the run and locks the row; a NaN clamps to the default. 100% returns the
   multiplier 1.0 before any clamp and clears the inline styles it ever set, so it draws as before. `MessageView`
   compares a memo per frame and restyles only on a change; nothing in the lane's per-frame code allocates.
7. **Cost and allocation.** 140% costs what 100% does, in the lane's run and in mine (below). The about 164 B a
   frame of devsave 22's paused scene is the same at 50, 100, 140 and 200% and was 164.3 at 100% before this lane
   (B282's report, same scene): not from B322.
8. **Tests: the lane's claim holds.** Its 8 old rules, re-planted one at a time on the reviewed code, fail 9 of its
   12 new tests (2, 7, 2, 2, 2, 4, 1 and 3 tests each). After the fixes every one of the 17
   `CutsceneSkipAutoInputTests` fails under some planted rule, and so does
   `PauseHoldsTests.ClearLetsEveryOwnerGoAtOnce`.

## Fixes (commits on the lane)

- 9368e713f `failed or quitting host drops the input hold`: `GameHost.DropAutoInput`, called from `Fail`;
  `StopGame` and `SuspendEditorGame` clear the hold; `PauseHolds.Clear`. Tests:
  `AFailedHostLetsAnUnfocusedWindowsAutoInputGo`, `AFailedHostKeepsAFocusedWindowsGameToldActive`,
  `AHostThatStopsItsGameLetsTheHoldGo`, `PauseHoldsTests.ClearLetsEveryOwnerGoAtOnce`.
- 3594ba732 `keys' two gates get an EditMode test`: `GameInput.KeyThisFrame`; tests
  `WhileOnlyFfxuSendsInputItsTapGoesAndNoPlayersKeyIsSent`, `PollKeepsThePlayersKeysMouseAndPadsBehindThePlayersGate`;
  `UI/README.md`.
- 9a3042006 `lift log lines only when a limit is lifted`: `BackgroundPower`, log text only.
- 96dbf63a4 `README says a test pins Poll's wiring`: one paragraph of `UI/README.md`.

## Runs (mine, on this head)

- `tools/unity.sh check`: FFXU compile ok, after each round (`review/run1` … `run3/step1.log`).
- `tools/unity.sh test EditMode "<filter>"`: the prompt's filter plus `Subtitle|PauseHolds|Focus|GameSettings`:
  239/239, 240/240, 241/241 (`review/run3/unity-EditMode.OuN2dDJb.xml`).
- Whole EditMode suite (`tools/unity.sh test EditMode`, the fixes touch `GameHost`, `GameInput` and `PauseHolds`):
  3705 tests, 3667 passed, 0 failed, 38 skipped (ignored, the usual ones), exit 0 (`review/full-editmode.step`,
  `review/full-editmode.xml`).
- Planted faults: 21, one EditMode run each, 21 caught (`review/mutations.txt`, `review/mutate.py`). The lane's 8;
  mine: the paced tap and the wall-timed tap under the wrong gate; a failed host that keeps the hold; the dropped
  hold not told; `Poll` letting keys, mouse or pads go on FFXU's input; a host that stops its game and keeps the
  hold; `KeyThisFrame`'s answer not used; the player's gate without the focus; taps without FFXU sending input; a
  hidden window at full pace; `Clear` that lets nobody go; FFXU's input taking a focused player's keys away.
- `tools/unity.sh build linux64` of 9a3042006: "FFXU build linux64: Succeeded (0 errors)"; synced to x-left.
- Live on x-left, windowed, player 9a3042006, developer saves only, judged by the logs
  (`.scratch/xleft/20261214-16*.log`, `review/live-*.out`):
  - `--devsave=22 --selftest-cutscene-skip --skip-unfocused --background=save`: PASS. The whole skip ran unfocused:
    36.97 s, 5620 Unity frames (152 fps, limit 160 during the skip), 613 game updates; then "the limit lifted for
    FFXU's input is over: the window's own pace applies again (unfocused limit 30 fps)"; 1.5 s later limit 30.
  - `--devsave=6`, the same: PASS, 13.30 s, 1999 frames (150 fps), 224 updates, limit 30 after.
  - `--devsave=6 … --skip-plant-hold`: FAIL as it must ("the skip holds no auto input (autoInput=False)").
  - `--devsave=6 --selftest-cutscene-skip` (focused): PASS.
  - `--devsave=7 --selftest-cutscene-skip=choice --choice-worker=7 --skip-unfocused`: exit 1, "expected
    StopReason.Choice, got Control (worker=7, taps=1, map=70)": the unfocused tap reached the game (follow-up 1).
  - `--selftest-subtitle-scale=settings` (devsave 7): PASS, the row shows 1.40, not pinned by the command line.
  - `--selftest-subtitle-scale=field --devsave=22 --subtitle-scales=100,140` and `=battle --devsave=7
    --subtitle-battle=8,0,4`: PASS at 1861x1024 and, with `--subtitle-window=960x720`, at 4:3; Interface 100% and
    162%, Remastered and Classic, `safe=ok` on every shot. Battle at Interface 162% and 140%: the subtitle panel
    340x127 at x=114, the party panel at x=466, "clear".
  - `--devsave=7 --language=en --frame-limit=90 --selftest-background`, the GPU to itself: PASS. Focused 89.3
    frames/s; unfocused 29.9 frames/s at limit 30; minimized (window Hidden) 10.0 frames/s and 1.0 pictures/s, the
    game's picture work skipped on all 900 frames; back to Focused 89 ms after asking, first picture 11.2 ms
    later. A first run without the GPU to itself shared the box with three other players and failed only its two
    comparisons against its own focused phase (16.5 frames/s there; `review/live-bg-p7.out`).
  - `--devsave=22 --selftest-subtitle-scale=cost --exclusive`: PASS. Main-thread work, mean: 4.02 ms at 100%, 3.89
    at 140% (p99 6.92 and 6.26); GPU 2.79 and 2.73 ms; gc 165.5 and 165.7 B/frame. The box's CPU was 47% busy on
    average, so these are higher than the lane's quiet-box 2.54 / 2.55 ms; the pair inside each run is what counts.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/subtitle-skip-focus-review tools/xleft.sh --host x-left sweep 7 15 27`:
  3/3 self-checks PASS, 3 exact map/update matches, means 9.338 / 6.889 / 6.681, 3/3 within 12/255.
- `git merge-tree --write-tree` of this head with ffxu-dev: no conflicts, checked with 120d5a2b3 and with
  bd091b875 (ffxu-dev moved on after the lane's merge).
- Both boxes cleaned at the end: the x-left folder (610M) removed, nothing was on x-boss.

## Follow-ups

1. `=choice` on devsave 7 exits 1, focused or not, in the lane's runs too: the skip's Confirm brings the choice
   up, but the self-test expects `StopReason.Choice` and gets `Control`. The expectation needs a look; the
   unfocused tap itself is proven (taps=1, the line went on within about 2 s, not a 10 s stall).
2. `CloisterView` and Blitz Tech Copy's held key still gate on `host.Focused` and wait for the focus, as before.
   The new hold would fit them, and the Sphere Grid sweep (bug 1321).
3. A failed host leaves the game speed the skip had raised: `Fail` drops the input hold now, nothing restores the
   speed. Older than this lane, and the host is dead then (the player quits).
4. OWNER-CHECKS #213 (cutscene skip) and #259 (subtitle size) need new text: the skip no longer waits unfocused,
   and the default is 140%.
5. The paused Options scene of devsave 22 allocates about 164 B a frame at every subtitle size. Not from this
   lane (B282 measured 164.3 at 100% in the same scene); its origin was not looked for.
6. A player who had deliberately chosen 100% gets 140% once: the move cannot tell a choice from the old default.
   By design; 100% is still a stop of the row and stays once picked again. Reset and Confirm go to the default.
7. A skip in a hidden window was not run live (only the plain background self-test was). With Pause while
   minimized the skip waits with the game; otherwise its taps are decided at the 10 Hz loop.
8. `tools/xleft.sh --size WxH` does not change the picture of a windowed x-left run (1861x1024 either way); the
   subtitle self-test's `--subtitle-window` does.
