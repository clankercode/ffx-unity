land with follow-ups
reviewed head bc95c5981 (lane ready 73d363fe9 + ffxu-dev merge); review fix 39a95668a

# B294 dialogue-pages: independent review (Opus, high)

## Verdict

The per-page lock fixes the owner's bug for the whole class. A Confirm on a page with another `{01}` page after it
lets the game turn the page (or finishes the crawl). It never fast-dismisses the box, so every page shows at ×1, ×2
and ×4 with one press each, and the box still closes on the last page. The voice hold is right above ×1 and leaves ×1
alone. One real problem: it also slowed FFXU's cutscene skip (×8). I fixed that with a test (39a95668a). The rest are
small follow-ups.

## Findings

1. **Fixed: the voice hold slowed the cutscene skip.** `SndGetStreamState` also feeds the scripts' own voice waits
   (`Native_VoiceIsPlaying` 0x00d8, `Native_SoundWait_Poll` 0x00d9, msVoiceIsStreaming → 0x7067/0x7068, 0xc012
   StreamGetState). Above ×1 the hold returns "playing" until the line's ×1 time (cap 4 s), and the skip runs at ×8.
   So during a skip, every voiced line waited for its ×1 time, and the skip does not tap voiced captions to release
   it. Devsave 6 skip: before 9.84 s, lane head 10.38 s with 3 `VOICE_HOLD` lines at speed=8, fix **9.23 s with 0
   holds**. Same end state every time (map 70, story 113). A long voiced scene would skip at close to ×1 pace for
   its dialogue.
   - **Fix 39a95668a:** C# tells native when the skip runs (`ffxu_set_cutscene_skip_active`, pushed from
     `Ui.Tick` on change, like `SetMessageSkip`). `msg_skip::voice_hold_allowed(in_battle, cutscene_skip)` is false
     in battle or while the skip runs. A speed picked by hand (×8 too) keeps the hold.
   - **Test:** `no_voice_hold_in_battle_or_while_the_cutscene_skip_runs`. Mutation M4 (`!in_battle` only) fails it
     (exit 101).
2. **Story timing at ×2 (expected, by design):** above ×1 a voiced line stays up for its ×1 length, and scripts
   that wait on the voice wait with it. Devsave 6, the Besaid arrival scene played naturally at ×2
   (`--skip-natural-speed=2`, new dev-only option in this review): before 33.53 s, fix 35.57 s (+2.04 s, 5 holds),
   same end state. At ×1 it is unchanged: 65.15 s before, 65.18 s after, 0 holds. This is the brief's rule ("stays
   until … the game's own timing at ×1 would close it"). The owner should know a voiced scene at ×2 runs a little
   longer than half its ×1 time.
3. **Per-page lock checked against B98's Fast skip.** `decide_press` takes the per-page path only when `end_b != 0`
   (more pages): `GameTurnsPage` at st2c=2, otherwise `FinishCrawlAndHold`. The last page still goes through B98's
   fast dismiss.
   - Choice/number boxes (`atel_mode & 0x62`), tutorials/menus, battle, auto-advance and voiced lines stay
     ineligible, as before. Wait codes never reach the press path.
   - Devsave 82, talks 11/13/14 (4+2+3 pages), on fix 39a95668a:
     - ×1: 9/9 pages at 1.56-1.57 s, one press each, `end=next page` until the last;
     - ×2: 9/9 pages at 1.53-1.54 s;
     - before (ffxu-dev msg_skip) ×2: pages 1-3 `SKIPPED` (window closed on the first press). That is the owner's
       bug.
4. **Voice hold safety.**
   - ×1 is byte-for-byte unchanged: `speed <= 1.01` returns before any state is touched. ×1 runs show 0
     `VOICE_HOLD` lines, and "Tidus: Yeah!" closes at 0.600 s, the game's own time.
   - It can't stick:
     - the end is fixed once, relative to `opened_ms`, capped at 4 s;
     - `Slot::default()` runs when the window closes;
     - a new page resets the voice fields;
     - `reset()` runs on game stop;
     - one Confirm sets `voice_released`.
   - Live ×2: every voiced line closes on one press at 1.57-1.60 s; "Yeah!" closes at 0.620 s (0.331 s before).
   - Nothing else in ffx-unity-core reads `SndGetStreamState` except msg_skip and the battle path (BTL_STATUS is
     excluded). Lip sync and subtitles follow the game's own message windows, which stay open exactly as long as the
     script keeps them.
5. **Self-test** `--selftest-msg-pages` is dev-only (`GameSettings.Flag`).
   - Time-outs: 30 s stall, 150 s boot deadline, `--pages-seconds` end. A choice box with no press of ours stalls
     and fails at 30 s; it can't hang.
   - **Nit:** it flags the game's own ×1-length short voiced lines as FAST. "Yeah!" is 0.60 s at ×1, below
     `--pages-min-ms` 1000. So every voiced run says FAIL even when right (×1 and ×2 alike).

## Fixes

- 39a95668a `review(dialogue-pages): no voice hold while the cutscene skip runs`: native `voice_hold_allowed` + ABI
  `ffxu_set_cutscene_skip_active` + header, C# `FfxGame.SetCutsceneSkipActive` + `Ui` push, test; the
  cutscene-skip self-test's `--skip-natural-speed=S` (0.25-8; doc comment).

## Checks (head 39a95668a unless noted)

- Native:
  - `tools/native.sh clippy`: clean;
  - `test`: 696 passed / 0 failed (bc95c5981: core 599/0/2, all crates ok);
  - `build` + `install-unity`: ok.
- Mutations, each exit 101 with its test FAILED:
  - M1, no per-page rule → `a_press_never_skips_a_page_with_another_after_it`;
  - M2, no hold → `a_voiced_line_stays_up_as_long_as_at_x1_above_x1`;
  - M3, Confirm never releases → `confirm_while_the_voice_plays_closes_the_line_with_one_press`;
  - M4, skip flag ignored → `no_voice_hold_in_battle_or_while_the_cutscene_skip_runs`.
- Unity:
  - `tools/unity.sh check`: ok;
  - `test EditMode "MsgSkip|Message|Subtitle|GameSpeed|CutsceneSkip"`: 145/145 (both heads);
  - player build: ok.
- Live, x-boss hidden, run folder `dialogue-pages-review` (+ `-before` for the ffxu-dev msg_skip plug-in):
  - devsave 82 pages at ×1 and ×2, before/after (above);
  - devsave 6 skip 9.84 / 10.38 / 9.23 s;
  - natural ×1 65.15 / 65.18 s;
  - natural ×2 33.53 / 35.57 s;
  - log-scan ok on all.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/dialogue-pages-review tools/xleft.sh sweep 7 15 27`:
  - bc95c5981: 3/3 exact;
  - 39a95668a: **3/3 PASS, 3 exact map/update matches**, worst 9.18/255.

## Follow-ups

1. The hold is not limited to eligible dialogue windows. Any active window with a voice heard is held (menus and
   tutorials outside battle included). It is bounded by the line's ×1 time and one Confirm, and nothing seen breaks.
   Still, gating it on a `MENU_MAIN_MASK`/tutorial check would match the per-page rule's scope.
2. `MsgPagesTest`: don't count a voiced line as FAST when the game closes it by its voice ending. Or compare against
   ×1 time: updates/30 instead of `--pages-min-ms`. Then a correct voiced run PASSes.
3. Story time at ×2 grows by the held voice time (finding 2). If the owner wants ×2 scenes strictly half as long, the
   hold could release once the script, rather than the window, waits on the voice. That's an owner call.

## Owner check

At ×2, talk to someone with a long message (it shows half, then waits). Press Confirm once per page. Each page
should stay until you press, and the box should close only after the last page. Then watch a voiced chat at ×2:
each line stays up about as long as at ×1, and one press moves on. Then press the cutscene skip in a voiced scene:
it should run through as fast as before (no ×1-length waits on voiced lines).
