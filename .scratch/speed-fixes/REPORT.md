ready a672aaa9

# B190 speed-fixes: blitzball at the player's speed, no battle-intro music stutter above ×1

Branch `lane/speed-fixes` from ffxu-dev c82f4308. Commits: 5f2e5079 (blitzball), 65d8eb13 (music holds + check + docs),
ac6635c1 (map name in comments), a672aaa9 (count window ends with the battle).

## 1. Blitzball runs at the player's speed

**Cause.** Two rules dropped a match to ×1:
- reason 6 `BLITZ` (B170), while a `bltz*` event runs (`native/ffx-unity-core/src/minigame.rs`);
- reason 3 `BOOSTER_MAP`: FFXU follows the game's own `g_SpdCtrlExcludedMaps` (62, 355, 385). The pool is map 62. The
  owner's log (2026-12-10_0046_lchb08, player-log-tail lines 360 and 1417) shows exactly this one:
  `ffx minigame: x1 for a booster map (state 0x00000003), player speed x2 kept`.
  FFXU's speed is the host clock, not the PC booster, so the booster's own table never slowed a match by itself; only
  FFXU's rule did.

**Fix.**
- `minigame.rs:88` `pub const BLITZ_HOLDS: bool = false;` keeps reason 6 defined and reserved, off.
- `minigame.rs:147` new input `blitz_loaded` (the game's blitzball flag `g_AtelEventBltzFlag`, `blitz_loaded()` at
  `minigame.rs:463`), filled at `minigame.rs:591`.
- `minigame.rs:166` the booster-map rule skips while the blitzball flag is set (unless `BLITZ_HOLDS`), so pool 62 and
  355 run at the player's speed in a match or a drill. 385 (the chase of Sin) and Home's escape keep ×1: there the
  flag is never set.
- `minigame.rs:178` reason 6 only when `BLITZ_HOLDS`; `minigame.rs:590` the event scan skipped while off.
- `Runtime/UI/MinigameSpeed.cs:76` comment: reason 6 off since B190.
- Other mini-games (clocks, chocobo, butterflies, cactuars, Jecht Shot, Thunder Plains, conveyor) unchanged.

**Tests.** `minigame.rs:992` `game_clocks_and_blitzball_matches_are_mini_games` updated (drill 356, pool 62 and 355 with
the flag: NONE; 385 and Home's escape: BOOSTER_MAP; raw pad in the pool: RAW_PAD); new `minigame.rs:1015`
`blitzball_runs_at_the_players_speed`.

## 2. Battle-intro music stutter above ×1

**Cause.** Not the stream, the bus rate or the stretch. The room-load hold (B95, `StateView3D`) paused the whole mix
(`AudioPause.Hold`, a 240-frame fade out, then back in) each time it engaged. Entering a battle engages it again and
again: the owner's log (2026-12-09_2339_mihn00_a, player-log-tail lines 376-433) shows
`room load hold engaged for /btlmap/mihn/mihn00_b/ ... 5 more times`, released after 29, 33, 11, 11, 11, 11 ms. Six
fade-outs and fade-ins in the first second of the battle's music: the stutter. Above ×1 the game reaches the battle
map sooner than FFXU's assets, so the hold engages more often; at ×1 it mostly doesn't. The foliage reveal hold paused
the mix the same way.

**Fix (every music start, any speed).** A hold now pauses the sound only once it has lasted 0.25 s:
- `Runtime/AudioPause.cs:84` `DeferredAudioHold` (Begin/Tick/End; `--load-hold-audio-delay=S` sets the delay, 0 = the
  old way). The game's update hold alone already keeps new voices and scenes from starting unseen; what already plays
  keeps playing through a short hold.
- `Runtime/StateView3D.cs:399` hold → `LoadHoldAudio.Begin`, `:434` each held frame → `Tick`, `:443` release → `End`.
- `Runtime/Look/Foliage/FoliageRuntime.cs:491/503/520` the same for the reveal hold.
- `Runtime/AudioPause.cs:50` `NativePauses` counts every mix pause (for the check).
- The Esc menu and "Pause while minimized" still pause the sound at once (unchanged owners).

**Tests.** `Tests/EditMode/LoadHoldTests.cs:257` `ABattleLoadsShortHoldsLeaveTheMusicPlaying` (the owner's six holds:
0 pauses), `:276` `ALongHoldStillPausesTheSoundAndGivesItBack`, `:298` `ADeferredHoldSharesTheSoundWithTheEscMenu`.

**Live check.** `--selftest-results-load-flash --rlf-music-gaps`
(`Runtime/SelfTests/ResultsLoadFlashTest.cs:72`, counted at `:206` and `:220`) counts, per battle, the mix's pauses
(`startPauses`) and the output's underruns (`startUnderruns`) from the battle request until 2 s after the battle drew;
fails on any.

**Live results** (x-left, hidden, devsave 7, `--battle=3,0,0`, 10 won battles per run: 5 at ×2 then 5 at ×4,
`--rlf-always1x=off`; "before" = `--load-hold-audio-delay=0`, the old way, same player):

| run (player a672aaa9) | battle starts | mix pauses | output underruns |
|---|---|---|---|
| before, round 1 | 10 | 1 (#6, the first at ×4) | 0 |
| after, round 1 | 10 | **0** | 0 |
| before, round 2 | 10 | 3 (#1 ×2, #6 ×4) | 0 |
| after, round 2 | 10 | **0** | 0 |

Before: 4 gaps in 20 starts; after: 0 in 20, at ×2 and ×4 (logs `.scratch/speed-fixes/logs/player2-*.log`). An earlier
pair on player ac6635c1 gave before 3 / after 1. That one was the field room after a battle under 2 s long, not a
battle start, so the count window now ends with the battle (a672aaa9). The holds that paused the sound in the before
runs were 284 ms and 693 ms on the first battle and 6 ms on the first ×4 battle. The 0.25 s rule still pauses the
sound for long holds, which is wanted (a voice or scene must not run on unseen). The underruns were 0 everywhere, so
the queue never ran dry while a short hold kept the music playing.

**Blitzball live** (x-boss, hidden, devsave 28, `--speed=2 --minigame-expect=none`, 60 s each):
- match (`--minigame-warp=62,0`, event bltz0000): `PASS (60 s with no hold, speed never below x2 (min x2))`;
- tutorial drill (`--minigame-warp=356,0`, event bltz0006): same PASS line.
Logs `.scratch/speed-fixes/logs/player-blitz-{match,drill}.log`.

## Checks

- `tools/native.sh clippy`: clean. Native tests: 427 passed, 0 failed, 2 ignored (+ 1/1/1 doc and integration).
  Build + `install-unity`: ok.
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Minigame|GameSpeed|Speed|Audio|Music|LoadHold"`: 87/87 passed
  (`.scratch/unity-EditMode.jwU94Vnp.xml`).
- After the window fix: `tools/unity.sh check` `FFXU compile ok` (logs/check4.log); player rebuilt and synced.
- `tools/xleft.sh sweep 7 15 27` (player ac6635c1, same code bar the self-test): 3/3 PASS, 3 exact map/update
  matches, mean RGB difference 9.357 / 6.896 / 6.667 (all within 12/255).

Cost: the deferred hold is a few comparisons per held frame, and none outside a hold: no measurable main-thread,
render-thread or GPU change (nothing is drawn).

Pictures: none (sound and speed only; the numbers are the evidence). Logs: `.scratch/speed-fixes/logs/`.

## Owner check text

**Blitzball at your speed; no stutter in a battle's intro music** (lane B190 `speed-fixes`; next build).
- At ×2, play a blitzball match and the blitzball tutorial drills: no "Game speed ×1" toast, they run at ×2 the whole
  way (half-time and results too).
- At ×2 and ×4, start a dozen battles (the Mi'ihen Highroad is where you heard it): each battle's intro music plays
  through without fading out and back in.
- The other mini-games still drop to ×1 with the toast.

Check 165 (B170) changes: its blitzball line no longer holds. New text for its first bullet: "At ×2, play a Calm
Lands chocobo course, the Remiem race, a Macalania butterfly hunt and a cactuar hide-and-seek. Each shows the toast,
runs at ×1 while it's on, and goes back to ×2 about 2 s after it ends. Blitzball matches and drills stay at ×2 (B190)."
