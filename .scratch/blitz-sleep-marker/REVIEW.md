land
reviewed head 3c89aee20

## Findings

1. **Atel sleep variable, blitzball scripts, and slot order (verified read-only — no blocker).**
   Audited every `bltz*` EBP in `FFX_Data.vbf` (`ffx script disasm`, EBP variable tables, English message tables) and
   the ff33 blitzball RE notes:
   - `bltz0000` (room 62; all real matches: story final, exhibitions, leagues, tournaments; `cn_`, `psv_`, `psvcn_`
     variants have identical descriptors): `v95` is `i32[16]` in storage 6 at offset `2956` (`0xb8c`). Every write in
     the 1.99M-line script is `800` (all 12 swimmer workers plus worker 36), `v95[s] - 1` (worker 36 per-tick
     countdown), or `0` (wake-up / reset).
   - `bltz0002` (room 352, unused `Msg Missing` stub): `v94` is `i32[16]` in storage 6 at offset `2892` (`0xb4c`);
     `Layout::Later.number(95) == Some(94)` matches.
   - `bltz0001`, `bltz0004`, `bltz0009`: all unused `Msg Missing` stubs. `bltz0005` (room 355, Luca tutorial): Status
     Ailments › Sleep is text-only (message 56); `Layout::Tutorial.number(95) == None`.
   - Slot order verified across all 12 swimmer workers (`slot = worker_id - v175`, `v175 = 2`) and worker 36's keeper
     checks (`5` and `13`): Team A = slots `0..=4` field + `5` keeper; Team B = slots `8..=12` field + `13` keeper;
     slots `6, 7, 14, 15` bench/unused.
   - `Native_MinimapSetMarker` in `bltz0000` checks only `v95[slot] > 0` (swapping awake 518/517 to 512 and pass-target
     1574 to 1568). Other statuses are separate arrays — poison (`v70`, `v226`, `v281`) and wither (`v71`-`v76`,
     `v227`) — and do not alter the game's minimap markers.

2. **Native safety & ABI (verified; hardened in `77708a77c`).**
   - Strictly read-only (`Source::read` only; never writes guest memory — clean under B363's EditMode corruption audit).
   - Every read is bounds-checked (`MAX_VARS`, `index < length.max(1)`, `Arena::read`).
   - `ffxu_blitz_state` refuses cleanly when no match or no game is loaded, when `out` is null, or when a v2 caller
     passes `cap = 800`.
   - Fixed `FfxGame.BlitzRecordBytes` doc comment typo (`32-byte` -> `48-byte` status + sleep block, bytes 800..848).
   - Added EditMode assertions that `FfxGame.BlitzRecordBytes == BlitzState.WireBytes`, that a v2 header inside an
     848-byte buffer is refused and clears state, and that repeated `BlitzState.Decode` + `BlitzRadar.MarkerColour`
     allocate 0 B. Added native tests for the shipped `var::I32` descriptor clamping (`-5 -> 0`, `1500 -> 800`) and
     `ffxu_blitz_state` refusal on `cap = 800`, null `out`, and null `g`.

3. **`--blitz-sleep` live drill bugs (BLOCKER for live proof — fixed in `14927000f`).**
   - Opening the implementer's pictures (`.scratch/blitz-sleep-marker/pics/006-sleep-remastered.png`,
     `007-sleep-classic.png`) showed the drill fired on the very first update of room 62 while `fade True`,
     `HalfLength == 0`, and all 10 field swimmers were stacked at `(0, 0)` on a solid black screen — burying both
     sleeping field markers (slots 0 and 8) and their arrows, leaving only keeper slot 5 visible.
   - `SleepDrill` also never checked markers after clearing `radar.AsleepForTest = null`, so a marker stuck darkened
     after waking would still report `PASS`.
   - Fixed via `SleepDrillReady` (waits for `!fading`, `radarShown`, `HalfLength > 0`, 12 placed swimmers spread across
     the pool), `PickSleepDrillSlots` (prefers unobstructed non-holder swimmers from each team plus a keeper),
     `SleepAfterWrong` (asserts every marker restores after clearing the override), `try/finally` cleanup, and an
     `after` screenshot.

4. **Radar look, contrast, waking, and class check (visually verified).**
   - Opened and inspected `.scratch/blitz-sleep-marker/review-pics/004-sleep-remastered.png`,
     `005-sleep-classic.png`, `006-sleep-after-remastered.png`, and `007-exhib-midmatch.png`: all 12 swimmers spread
     across the live Luca Stadium pool (`0 - 0`, `5:00 left`); sleeping blue midfielder (slot 2, `#3e72a5`), sleeping
     orange midfielder (slot 10, `#a5612e`), and sleeping blue keeper square (slot 5) are clearly darkened (65%
     channels, ~37% luminance, heading arrows darkened too) while remaining readable in both Remastered and Classic
     looks, and immediately restore to full colour in `006-sleep-after-remastered.png`.
   - 0 B per-frame allocation verified (`DecodeAndMarkerColourAllocateNothing`).
   - Class check: `BlitzCards` technique card only shows for our holder under Action Commands (a sleeping swimmer
     cannot act) and its setup card only runs in `bltz0200` (team menus); Lua `ffxu.blitz.state().swimmers[i]` exposes
     read-only `asleep` and `sleep` (documented in `docs/modding.md`, tested in `ModdingTests`); no bundled Lua mod
     draws blitzball players.

5. **Real-match Nap tech check (`3c89aee20`).**
   - Audited all 110 developer saves: only Team 2 (Al Bhed Psyches: Eigaar Nap Shot, Blappa Nap Pass, Berrik Nap
     Tackle) carries Nap techs, and no developer save defaults to `opp == 2`. Added `--blitz-exhibition=TEAM` +
     `real-sleep` shot capture (`3c89aee20`) and ran full live Exhibitions against Al Bhed Psyches on developer saves
     82, 52, and 108: all three matches passed with 0 exceptions and fired Nap Shot (Eigaar) and Nap Pass (Berrik)
     live, though RNG did not proc sleep (Jumal caught Nap Shot; Ropp intercepted Nap Pass), so an unscripted in-game
     sleep proc stays on the owner check below.

## Fixes (with commits & failing-first tests)

- `6d0eea4a4`: merged `ffxu-dev` into `lane/blitz-sleep-marker`.
- `14927000f`: fixed `--blitz-sleep` timing (`SleepDrillReady`), unobstructed non-holder slot selection
  (`PickSleepDrillSlots`), post-wake restoration assertion (`SleepAfterWrong`), `finally` cleanup, and `sleep-after`
  picture (EditMode `BlitzSleepTests` red 3/6 -> green 6/6).
- `77708a77c`: hardened v3 ABI, `FfxGame.BlitzRecordBytes` size match and 48-byte doc fix, v2-in-848-byte refusal,
  0 B decode/marker-colour allocation test, `var::I32` sleep clamping test, and `ffxu_blitz_state` null/v2 refusal
  test.
- `3c89aee20`: added `--blitz-exhibition=TEAM` and `real-sleep` capture (`ExhibitionKeySelectsExhibitionAndOpponentInSetupMenu`
  red 0/1 -> green 1/1; `docs/dev-tools.md` updated).

## Checks

- `tools/native.sh clippy`: clean (0 warnings).
- `tools/native.sh test linux`: 821 passed, 0 failed, 4 ignored, 0 game-gated tests skipped (includes all 6 blitz
  sleep/ABI tests).
- `tools/native.sh build linux` & `install-unity linux`: built and installed at `77708a77c`; SHA-256 verified identical
  between `.build/native/linux/libffx_unity_core.so`, Unity plugin, and built Linux player.
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Blitz|Modding"`: 206/206 passed (0 failed, exit 0).
- `tools/unity.sh build linux64`: `Succeeded (0 errors)` at `3c89aee20`.
- Live (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-sleep-review`, `--host x-boss --headless`, `3c89aee20`):
  - `--blitz-sleep` drill (devsave 24, warp 62,0, log `20261215-045834-195773.log`): PASS, exit 0, 0 exceptions;
    swimmers `2,10,5` darkened (`3e72a5`, `a5612e`) in Remastered and Classic, all restored after. Visually verified
    `.scratch/blitz-sleep-marker/review-pics/004-sleep-remastered.png`, `005-sleep-classic.png`, and
    `006-sleep-after-remastered.png`.
  - Exhibitions vs Al Bhed Psyches (`--blitz-warp=347,0 --blitz-exhibition=2`, devsaves 82, 52, 108; logs
    `20261215-045844-199571.log`, `20261215-050205-275104.log`, `20261215-050215-279144.log`): 3/3 PASS, exit 0,
    0 exceptions; Nap Shot & Nap Pass fired live (no sleep proc on those seeds); visually verified mid-match radar in
    `.scratch/blitz-sleep-marker/review-pics/007-exhib-midmatch.png`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-sleep-review tools/xleft.sh --host x-left sweep 7 15 27`: 3/3 PASS,
  3 exact map/update matches, 3/3 within 12/255 (means 9.338, 6.891, 6.681; exit 0).
- Cleaned both boxes (`--host x-left clean --all`, `--host x-boss clean --all`); `python3 -I tools/check-privacy.py`
  clean.
- Left in `.scratch/blitz-sleep-marker/`: implementer's `PROMPT.md`, `REPORT.md`, `pics/`, logs, plus review logs and
  cited screenshots under `review-pics/` (untracked).

## Follow-ups

- None blocking. Other blitzball statuses (poison `v70`/`v226`/`v281`, wither `v71`-`v76`/`v227`) do not alter the
  game's own minimap markers and remain separate Atel arrays if ever wanted later.

## Owner check

327. **Blitzball radar: a sleeping player's marker is darkened** (B362 blitz-sleep-marker, 3c89aee20). In a blitzball
     match, land or take a sleep tech (Nap Shot, Nap Tackle, Nap Pass — e.g. against the Al Bhed Psyches): the sleeping
     player's radar dot (or keeper square) and heading arrow darken immediately in both looks (F7) while staying
     readable, and brighten back to full team colour as soon as he wakes.
