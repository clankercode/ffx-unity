land with follow-ups
reviewed head 428f98465

# Review of lane B582 cutscene-speed-hang (independent review, effort high)

Reviewed the lane's code head c74a92f24 and its REPORT (feafa0125), after ffxu-dev was merged into the lane
(f7abcf21a, then 5b5fb4444: release-package and two docs commits, no shared file), plus this review's two fix
commits and one more ffxu-dev merge after the gates (428f98465: four documents, no code). Central question: the
hold existed for reasons; removing it must not bring any of them back.

## What the lane removes, and only that

In `native/ffx-unity-core/src/msg_skip.rs` the non-test diff against ffxu-dev is one thing: the voice-end hold.
`Slot::hold_voice_end`, `Slot::on_confirm`, the fields `voice_hold_until_ms` and `voice_released`, the function
`voice_hold_allowed`, the `VOICE_HOLD` trace line, and the Confirm note in `on_control_message_window` are gone.
`on_snd_get_stream_state` now notes the voice's end for the self-tests and returns what the game's function
returned, at every speed. Nothing else in the press path changed (`decide_press_in`,
`handle_confirm_press_before_ctrl_workers`, `restart_page_locks`, `is_window_status_held`, `on_atel_windows_busy`
have no hunk). The rest of the lane is C#: the self-test component's natural mode, `GameAudio`'s WAV capture,
`MsgPagesTest` judging a voiced line against its x1 time over the speed, comments, and `docs/dev-tools.md`.

## 1. B294: does a page opened with Confirm still stay up until Confirm?

Yes. Two things were fixed in B294, and only one of them is removed here:

- B294's record (`.scratch/landed/dialogue-pages/STATE.md`, REPORT) says the owner's two-page box was unvoiced:
  B98's fast dismiss called `TOMessageCallF8` for every remaining `{01}` page and closed on one press. Its fix is
  the per-page lock. B582 does not touch it.
- Voiced lines close when their voice ends; at x2 and x4 that was half and a quarter of the x1 time. Its fix was
  the hold. B582 removes it on purpose (the owner: the scene should not hang or take longer).

Proof, new tests that drive a two-page talk box through the hooks with Confirm on the pad at x2, x3 and x4
(`a_two_page_talk_box_takes_one_confirm_per_page_at_every_speed`):
- A press at once, on a crawling page, is held: `Atel_WindowsBusy` answers 2 inside that pass, the page is not
  turned or closed, only its crawl is finished.
- 200 ms later page 1 is shown in full: the press is not held and no byte of the box changes (the game turns the
  page itself).
- Page 2 starts its own lock at the turn (90 words: 46 game ticks, 5 with Fast message skip). A second press at
  once on it (a double tap) is held and closes nothing.
- Page 2 shown in full with the script waiting: its crawl ticks are over, and a press while the lock's clock reads
  20 ms is held by the 150 ms floor: `TOGetMessageStatus` reads 2. At 200 ms the press is the game's own close:
  nothing is written.
- The test feeds the lock's two halves apart, as the lock reads them: crawl ticks by driving the box's control
  tick, the clock by setting the page's start time. The real clock only ever grows, so a slow run moves a page
  further out of its lock, never back into one (the one age read as inside the floor is 20 ms, 130 ms from its
  edge).

The mechanism that keeps a page up is the per-page lock (`Slot::decide_press_in`: a press inside a page's lock is
`FinishCrawlAndHold`; on a page shown in full with another after it, `GameTurnsPage`; the lock restarts at each
page turn in `restart_page_locks`). It never depended on the hold. The same holds on ffxu-dev's implementation:
with the old `msg_skip.rs` and the lane's tests, every page-lock test passes and only the three voice-end tests
fail (item 6).

A voiced two-page box (`a_voiced_two_page_box_is_left_to_the_game_at_every_speed`) was never under that lock or
under B98: a `0x2002` window is not eligible, and a voice on standby or playing marks every slot `saw_voice`.
FFXU holds no press for it and writes nothing to it at any speed; its pages are turned by the game's own
`TOFuncPadMessageNormal` and it is closed by its script, as at x1. When the voice ends, `SndGetStreamState`
says so at once (the hold answered 1 there).

The trade, stated plainly: above x1 a voiced line is up 1/speed of its x1 time unless the player presses sooner
(B294's own numbers: "Yeah!" 0.60 s at x1, so 0.30 s at x2 and 0.15 s at x4). The old hold did not protect a
voiced box with pages either: the first Confirm released it. Whether the game's scripts have voiced boxes with
`{01}` pages was not counted here (follow-up 3).

## 2. B307: is any code left that only existed for the hold's scopes?

One name and a few comments, fixed in `41b920633`:
- `VOICE_HOLD_CAP_MS` (4000) was the hold's limit. It still caps what `ffxu_message_voice_x1_ms` reports, so it is
  `VOICE_X1_CAP_MS` now; the ABI and its value are unchanged.
- Comments on `MAX_PRE_VOICE_TICKS`, `clear_room`, and the header `ffx_unity_msg_skip.h` described a hold.
- Still live, not dead: `is_dialogue_window` and `borderless_label` (which windows the per-page lock takes, B307
  and B380) and `MAX_PRE_VOICE_TICKS` (which windows `voice_x1_ms` reports, B380). No settings row, Lua name,
  tool, or other doc mentions the hold; `git grep` over the tracked files finds only the B307 and B311 briefs
  (history), OWNER-CHECKS 273 and 283 (follow-up 2), and one comment in the lane's self-test that says "before
  B582". `ffxu_message_voice_x1_ms` works: its unit tests pass unchanged
  (`a_playing_voice_still_reads_as_playing_and_its_end_is_recorded`: 0 while the voice plays, 600 ms at its end,
  -1 without one), two of the new tests read it at x1 to x4, and
  `a_window_open_long_before_the_voice_does_not_take_it` pins B380's rule at both sides of the 30-tick line.

## 3. B380: Cid's line on the airship at x3

Not changed, so neither better nor worse. B380's case was a window open before the voice starts (the Help bar):
the hold took it for the voice's line and held the end for up to the x1 time. B380 excluded borderless labels
and windows open for more than 30 ticks, so that voice already ended at x3 time (B380: 0.932 s from Confirm to
the new map). With no hold at all it still does. Those two exclusions remain in the code and now only decide
what `voice_x1_ms` reports, which is what the new test checks.

## 4. x1 unchanged

At speed 1.01 or less the old `on_snd_get_stream_state` took the same path as the new one at every speed: note the
end, return the game's value. The removed `on_confirm` hook only set the hold's own `voice_released` flag.
`msg_skip.rs` no longer reads `requested_speed()` at all, so nothing it does can differ with the speed. On the C#
side the self-test component is added only under `--selftest-cutscene-skip`, and `GameAudio` gains one
`Volatile.Read` per audio callback (null when `--skip-wav` is off). The lane's x-left x1 run: scene 68.89 s, the
longest a voiced line stayed up after its voice 0.087 s.

## 5. Self-tests

- `--skip-voice-linger-max`, `--skip-natural-max`, `--skip-clip` and `--skip-wav` are read only in the self-test
  component's `Awake`, which runs only under `--selftest-cutscene-skip=natural`. With the flags off nothing of it
  exists.
- `GameAudio.BeginCapture` has one call site, in `TickNatural` under `_wavPath != null`. The audio thread copies
  into a fixed buffer under a lock and allocates nothing. The buffer (up to 46 MB for 120 s) is made on the main
  thread under the flag.
- `TrackVoiceLinger` does 8 P/Invokes per `LateUpdate` in natural mode only, and allocates only at a line's end
  and at `Finish`. The clip's `Frame()` is called after `WaitForEndOfFrame`, under `--skip-clip` only.
- IL2CPP-safe: P/Invokes, coroutines, no reflection emit.
- Fixed in `119b6aca9`: `RecordClip` changed the frame rate and set `_clipDone` at the end of its loop, so a throw
  in the clip left `Exit` waiting its 30 s and the frame rate changed. It is a `try`/`finally` now.

## 6. Fail-first (msg_skip.rs put back to ffxu-dev locally, then restored)

- ffxu-dev's implementation with the lane's tests: exit 101, 17 passed, 3 failed
  (`an_ended_voice_reads_as_ended_on_every_later_poll`,
  `a_playing_voice_still_reads_as_playing_and_its_end_is_recorded`,
  `a_voiced_line_ends_when_its_voice_does_at_every_speed`). The same three as the REPORT says.
- ffxu-dev's whole file (old tests on old code): exit 0, 26 passed, 0 failed.
- The file was clean again after each run (`git status` empty for it).

## 7. The REPORT's follow-ups

Stated plainly in the REPORT and left out of this lane, as asked: the room load takes about 4.5 s at every speed;
`IWK_us.webm` refuses catch-up and draws at 5 to 25 fps on x-left; the 40 s watchdog line comes from upstream's
`check_hang` when a report pauses the player (535 of 549 reports).

## Fixes

- `41b920633` lane(cutscene-speed-hang): review: page tests, x1 cap rename: three tests (items 1 and 2), the
  rename, comments.
- `119b6aca9` lane(cutscene-speed-hang): review: clip wait ends on a throw: self-test only.

No fix changes what the player sees, so no player run was done.

## Checks on the final head (`428f98465`)

- `tools/native.sh test linux msg_skip`: 23 passed, 0 failed, 1027 filtered out (2.4 s).
- `tools/native.sh test` (whole suite): 28 result lines, 1149 passed, 0 failed, 4 ignored (498 s).
- `tools/native.sh clippy`: clean, 0 warning or error lines (269 s).
- `tools/unity.sh check`: "FFXU compile ok", exit 0 (817 s).
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`: ok, the filter selects all 1 changed test
  class (`FFXU.Tests.MsgPagesTests`, +43 lines, 6 tests).
- `tools/unity.sh test EditMode "<filter>"`, total 382,
  passed 382, failed 0, skipped 0 (80 s; 23 GB free, no wait).
- Filter: `MsgPages|MsgSkip|Message|Subtitle|CutsceneSkip|GameSpeed|Audio|Voice|FrameClip|QuitCodes|SelfTestRetapGuard|
  FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`.
- Before the fixes, on the lane head feafa0125: msg_skip 20 passed, 0 failed; clippy clean; `unity.sh check` ok.
- The gates ran on 119b6aca9, the last code commit. ffxu-dev moved afterwards and was merged (428f98465: ffxu-dev at
  181f1bdf7, two docs and two report files); `git diff 119b6aca9 428f98465 -- native unity tools` is empty, so the
  code the gates ran on is the final head's. Only the filter check was rerun on the merged head (same answer).
- No player run.

## Follow-ups (out of this lane)

1. The REPORT's three: room load time at every speed; `IWK_us.webm` catch-up and its frame rate on x-left; the
   watchdog line during FFXU pauses.
2. `docs/lanes/OWNER-CHECKS.md` 273 and 283 (1) are no longer true (the lead's file): a voiced line at x2 is up
   half its x1 time now, not "about as long as at x1".
3. Not counted: whether any voiced script box has `{01}` pages. FFXU writes nothing to such a box at any speed;
   what closes it is the game's script (its own voice waits: `SndGetStreamState` is called from the Atel and
   sound natives, never from the TO message code). If one loses a later page above x1, that is the script's own
   timing running faster, the same trade as every voiced line.
4. `TrackVoiceLinger` takes every window that claimed the voice for a voiced line. A voiced box a script keeps up
   for its own reason (over 0.5 s past its voice) would FAIL the natural check on another scene. Dev self-test.
5. `--skip-wav` allocates its capture buffer on the main thread (dev self-test only).

## Owner check

In a build, at x2 and x3 on devsave 6 (Besaid's arrival): every voiced line ends with its voice, with no silent
wait and no Confirm needed. A long unvoiced talk box (a Kilika villager) still takes one Confirm per page. Say
whether x4 is too quick to read ("Yeah!" is up 0.15 s there).
