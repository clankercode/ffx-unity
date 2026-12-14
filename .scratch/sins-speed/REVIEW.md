land with follow-ups
reviewed head 20d5af76a

# Review of B351 sins-speed (Opus, high)

Lane head 7e0275708 (implementer); review fixes on top. Diff `git diff ffxu-dev...lane/sins-speed`.

## The cause, checked against the game

- `Sg_CanSpeedUp` (0x0081fd30) has exactly one caller in FFX.exe: `Sg_FrameSync` (call at 0x822187). With fewer than 2
  frames due, or a 0 answer, the sync holds one tick per update; otherwise it folds the due frames into `g_VoiceHold`.
- `SpdCtrl_IsSpeedingUp` (0x006f7330) reads the booster level `u32[0x00ce82b4] != 0` and is called only from
  0x81fd91, inside `Sg_CanSpeedUp`. When it says yes, `Sg_CanSpeedUp` returns 1 at once, after calling every callee and
  before any refusal. So the booster's answer is "yes, in every room, while the booster is on". The booster's own
  exclusions (maps 0x3e/0x163/0x181, map 0x118's story point, its timed magic) live only in
  `SpdCtrl_ScaleElapsedTime` (0x6f7340, called from `Sg_MainLoop`), and they scale the time, not this answer.
- FFXU's `answer(original, speed, keep)` returns 1 above x1 and the game's value otherwise. That is the booster's
  answer at the one place the game asks, and nothing more. The callees still run first (`next.call`), as in the
  original. The booster has one other effect that FFXU does not copy and need not: `SpdCtrl_UpdateSubtitleMute`
  (reads 0x00ce82b4 at 0x6f71cb/0x6f723b) mutes battle subtitles while it is on.
- The ported decision (`ffx_sg::state::bridge::can_speed_up`) is checked against FFXU's `refusal` on 50,000 random
  inputs (lane test), and with the booster on it answers 1 every time.

## Safety of the class

| Refusal | Where | Folding above x1 safe? |
|---|---|---|
| 8 control levels (klyt00, sins02, mtgz00, guad00, kino02, bika04, bsil01, guad06) | walking | Yes: field walking. Timed games in these areas (the bika0000-0300 clock loops, mtgz0700's challenge) are FFXU x1 holds (`minigame.rs`), which set the clock to x1 first, so `answer` keeps the game's 0. |
| 9 story points: maca00, mihn06, mihn00/07/08 (one rule, flag 0x2de), bsvr00 (Valefor bits), sins07, ssbt03 (flag 0xc3f), lmyt01, stbv01 (flag 0xb68), slik02 | scripted story moments (map, level, scenario flag), incl. the Echuilles battle on slik02 | Yes: the booster folds every one of them already. A fold runs `Sg_MainLoop` once per due frame (`updateFFX` loops while `g_VoiceHold`), so no game frame and no input poll is skipped, only drawn frames. The one timed loop in these rooms the census finds (ssbt0300 w30's clock) is an FFXU hold. Voice-synced cutscenes use the separate `g_SyncOn` path, untouched. |
| Battle magic 0x132/0xa9/0x1b5/0x1b6/0xcd, and 0x14a/0x14c/0x17d on stbv01 (0xd0) | battle effects | Same set as the booster's magic table; FFXU's reason 4 holds them at x1. |
| Video without movie camera, movie fade | movies | Movie speed stays capped by `media::set_requested_speed` (x2); a fold here is what the booster does. |
| 3 shatter buffers (`opu_mdc_break`) | battle shatter | Booster folds it; B23's shatter follows the game's frame counter, not the update count. |

Order of the checks: FFXU's holds act on the host clock (`PauseView.TickMinigame` -> `MinigameSpeed.Tick` ->
`game.SetSpeed`), and `speed_up` reads `clock.speed()` each call, so a hold at x1 always wins over the fold. The hold's
one-frame lag (detect, then set) existed before B351 and folds at most one update. The icicles live run below confirms.

At x1 and below `answer` returns the game's value exactly (test `at_x1_and_below_the_game_answers`, sweep below).

## Findings

1. **The A/B switch could not be reached on the test box** (fixed). `FFXU_SPEED_UP_REFUSALS=1` was only an
   environment variable; GameHost sets no flag for it and `tools/xleft.sh` can't pass a player environment variables,
   so the documented "before" could not be run on x-left (the lane's before came from an older build).
2. **Two story-point levels unnamed, log line hash-only** (fixed). 6991 = `sins07` (refuses while
   `Atel_WindowsBusy` is 2 outside battle), 1761 = `slik02` (the Liki's deck: refuses in battle while no magic plays,
   the Echuilles fight). Every level hash in both tables is now named and checked by hashing the name with the game's
   `hashU`. The lane's "nine story points" count was right (eight levels + one three-map rule); the docs now say which.
3. **Log line** (no change needed): `note` logs once per change of (reason, level, overridden); a speed change from
   x2 to x4 alone does not log again. Per tick it takes one uncontended mutex and compares a small tuple; nothing
   allocates. `inputs()` re-calls the nine getters only on ticks the game refuses (sins02 walking: every tick), all
   plain getters without side effects outside `Atel_RunCtrlWorkers` (msg_skip's busy override is scoped there);
   sins02 x1 stays at the lane's before rate (19.6 ticks/s now, 19.4 before).

## Fixes

- cab79a8eb `--speed-up-refusals` flag (GameSettings.SpeedUpEnv, like `--no-fast-load`); SpeedUpFlagsTests failed
  before (no flag, no variable), 3/3 after.
- 20d5af76a `STORY_LEVELS` + `room()`, room in the log line, docs; `every_refusing_level_is_named_by_its_hash` failed
  before (empty table), passes after.

## Checks (reviewed head)

- `tools/native.sh clippy`: clean. `tools/native.sh test linux`: 777 passed, 0 failed, 4 skipped.
- `tools/unity.sh check`: FFXU compile ok. `tools/unity.sh test EditMode "Minigame|Speed|GameRate"`: 107/107.
- Live, x-left exclusive, reviewed head, 8 s windows, ticks/s (yes/no answers):
  - sins02 (devsave 109): x1 19.6 (0/156), x2 60.1 (68/0, 7.07 ticks per update), x4 67.5 (60/0, 9.15 per update).
  - sins02 with `--speed-up-refusals`: x1 20.1 (0/160), x2 20.5 (0/163), x4 18.9 (0/150): the old behaviour exactly.
  - Story points: mihn06 (devsave 36) x1 26.7 (0/195), x2 60.2 (478/0); mihn00 (devsave 32, the map rule)
    x1 30.1 (0/219), x2 60.2 (477/0).
  - Log: one `ffxu speed-up` line per change, naming sins02 (hash 503) and mihn06 (hash 1389); no repeats.
  - Icicles (sins05) at player x2: "x1 for a challenge loop (state 0x00070007), player speed x2 kept", back to x2
    after 7.3 s, PASS.
  - Sweep 7 15 27: 3/3 PASS, 3 exact map/update matches, worst mean RGB difference 9.333/255.

## Follow-ups

- The Mi'ihen map rule (mihn00/07/08, maps 95/120/127, flag 0x2de) matches by map, not level hash, so its log line
  prints room `-` (seen live: mihn00, hash 1609). Small: add those three level hashes to `room()`.
- sins02's x4 is capped by the room's own update cost (lane: ~96 ms of game work per x4 update); a cost lane for that
  room if the owner wants a true x4 there.
- The booster also mutes battle subtitles while on; FFXU doesn't, by design (no change).

## Owner check

In sins02 (inside Sin, the corridor after the airship), walk around at x2 and x4: it should run clearly faster than
x1 (x4 about 3x, limited by the room's cost). Timed mini-games (the icicles in sins05, Bikanel's sand
clocks) still drop to x1 with their toast.
