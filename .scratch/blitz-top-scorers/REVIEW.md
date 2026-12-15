land with follow-ups
reviewed head 8076c9566

# B384 blitz-top-scorers — independent review

Merged `ffxu-dev` at `6638961b5` (44 commits ahead), audited all game memory offsets and script logic against `upstream/ffx-rust` and the shipped `bltz*` event scripts, audited visibility, layout, Mod API 21, and steady-state cost, fixed four concrete defects with red-first tests, rebuilt and reinstalled the native plugin and Linux player, and re-verified live on `x-left` (Round 2 League match + half-time + Mods toggle + A/B cost, Exhibition hidden, and `sweep 7 15 27`).

## Findings and fixes

1. **False positive during half-time transitions and Yevon Cup tournament-bye fadeouts — FIXED in `e05f42cac`** (`native/ffx-unity-core/src/blitz_scorers.rs`).
   - Disassembly of `bltz0200.ebp` (lines 27266–27277, 27796–27807, 28323–28334) showed that when the Besaid Aurochs have a tournament bye (`v136 == 0`), `bltz0200` writes `1 -> v22` (`match_half = 1`) and fades out for 15 frames into `bltz0201` (map 212) with all windows closed (`window_msg` = `0xff`). Likewise half-time fade-in/out in `bltz0200` has no setup window open.
   - Previously `blitz_scorers::read` only checked `has_setup_window(blitz)` when `!half_time`, allowing `COMP_TOURNAMENT`/`COMP_LEAGUE` with `FLAG_IN_SETUP | FLAG_HALF_TIME` during those blank fadeouts and flashing the standalone half-time Top Scorers card.
   - Fix: require `has_setup_window(blitz)` (`16..=134`) for all `in_setup_event` frames, including `half_time`.
   - Red-first test: `blitz_scorers::tests::halftime_and_tourney_bye_without_setup_window_return_none` (failed with `left: 2, right: 0` before `e05f42cac`; passed 6/6 after).

2. **Stale Remastered/Classic frame on blitz-styled mod window after look change under Esc menu — FIXED in `119615d04`** (`ModWindows.cs`, `BlitzScorersTests.cs`).
   - `ModWindows.TickAnchored` updated `_classic` unconditionally when `LiveLook.Classic` changed, but only called `ModWindowFrame.Apply` inside `if (want)`. Switching between Remastered and Classic (F7 or Settings › Graphics) while the Esc menu hid mod windows (`want == false`) consumed `lookChanged` without updating `v.Root`, leaving the in-match Top Scorers window stuck in the old look after resuming.
   - Fix: track `FrameClassic` per `ModWindows.View` (initialized in `Layout`) and sync `ModWindowFrame.Apply` in `TickAnchored`/`TickFollow` whenever `want && w.Style == ModWindowStyle.Blitz && v.FrameClassic != _classic && !w.LayoutDirty`.
   - Red-first test: `BlitzScorersTests.BlitzWindowUpdatesLookWhenToggledWhileHiddenInEscMenu` (failed before `119615d04`; passed 7/7 after).

3. **Half-time `BlitzCards._setup` overflowed viewport at high UI scales, and mod rows had inverted font hierarchy — FIXED in `30a883ade`** (`BlitzCards.cs`, `ffxu.uss`, `BlitzScorersTests.cs`).
   - On Set Mark (`msg 37`, `_setupMark == false`), `BlitzCards.PlaceSetup()` pinned `_setup` by top-left at `(frame.x + 0.60 * frame.width, frame.y + 0.28 * frame.height)` with no viewport clamp or `maxHeight`; attaching the 5-row Top Scorers section pushed the bottom of the card off-screen at UI scale 1.5–2.0 (and `"Mark:"` off the top at 2.0). In addition, mod-section rows inherited 17px `.blitz-card-name`/`.blitz-card-value` under the 15px `.blitz-card-subhead`.
   - Fix: clamp `BlitzCards.SetupRect` inside `panelSize` (`ViewportInset = 8f`), re-apply clamped placement in `PlaceSetup()` on card size changes (`GeometryChangedEvent`) with `maxHeight = panelSize.y - 16`, and style mod rows with `.blitz-card-mod-row > Label { font-size: 14px; }` under the 15px bold subhead.
   - Red-first test: `BlitzScorersTests.SetupCardWithModSectionNeverPushesOffScreenAcrossAspectsAndScales` (failed on `16:9@1.75x mark=False` before `30a883ade`; passed 34/34 across `BlitzScorersTests|BlitzTests` after).

4. **API 21 card-section cap, `scorers_version()` steady-state allocation, and unresolved/language name caching — FIXED in `8076c9566`** (`ModHost.Api21.cs`, `BlitzScorers.cs`, `ModRuntime.cs`, `docs/modding.md`, `BlitzScorersTests.cs`).
   - `ffxu.blitz.set_card_section` had no cap on distinct section IDs per mod (unlike `MaxWindows = 16`). Added `MaxBlitzCardSections = 4`, tracked per `Mod` and freed on `clear_card_section` / `StopApi21`, and documented it in `docs/modding.md`.
   - `ffxu.blitz.scorers_version()` allocated a fresh `DynValue.NewNumber(...)` on every 30 Hz `ModEvent.Update` call (even outside blitzball). Cached `BlitzScorersZero` and per-mod `BlitzScorersVersionNum`/`BlitzScorersVersionDyn` for zero-allocation steady-state polling.
   - `ffxu.blitz.scorers()` previously cached unresolved `"#id"` player names or empty team names until the next goal, and did not invalidate when language changed. Now skips caching while any row name is unresolved, and `ModRuntime.SyncBlitzNameCache` bumps `BlitzScorers.Version` on live language switch.
   - Red-first test: `BlitzScorersTests.Api21CardSectionCapAndUnresolvedNameRetryAndZeroAllocVersionPoll` (failed on per-mod cap before `8076c9566`; passed 280/280 across `Blitz|Modding|ModWindows|HudAvoid|LuaApi` after, including hot-reload cleanup verification).

## Audit notes

- **Game truth (verified against `upstream/ffx-rust/docs/formats/save.md`, `ffx-state/src/read.rs`, and `bltz0000`/`bltz0002`/`bltz0200`/`bltz0201` EBP scripts):**
  - All 10 `g_SaveData` (`0x0112_ca90`, storage 0 `+0x1ec`) offsets and types match the shipped EBP variable tables to the byte (`+0x0bec` `u16` `story_progress`, `+0x0c74` `u8[6]` `BlitzballTeamSizes`, `+0x1606` `u8[48]` `BlitzballTeamRosters`, `+0x1640` `u8` `match_half`, `+0x1672` `u8` `league_round`, `+0x167a` `u8` `competition_mode`, `+0x169f` `u8` `tourney_state`, `+0x16a2` `u8[100]` `goal_log`, `+0x1894` `u16[60]` `league_goals`, `+0x190c` `u16[60]` `tourney_goals`).
  - `bltz0000` and `bltz0002` both check `v0 > 582` for post-Luca play (`560`/`575` = Luca story match), write `player_id` or `player_id + 100` to `goal_log[v18]`, and in overtime (`v17 == 1`) increment `v18` before writing (leaving a sentinel `92` gap). `bltz0200` pre-fills all 100 slots with `92` when `match_half == 0` before any setup window opens; `bltz0201` commits `goal_log` (`!= 92`, `% 100`) into `league_goals`/`tourney_goals` at full-time and resets `match_half = 0`. Because `Layout::of_any_event` excludes `bltz0201`, goals are never double-counted at full-time and stale logs from a prior match are cleared before kickoff.
  - Tie ranking: `bltz0201` uses standard competition ranking (`1, 1, 3, ...`, `v172`/`v173`), matching `blitz_scorers.rs`; ordering `ours` first among ties is intentional so Besaid Aurochs players are not hidden by a multi-way tie in the top-5 window.
  - Read-only: confirmed zero guest-memory writes across `blitz_scorers.rs`, `abi/blitz.rs`, `FfxGame.Blitz.cs`, and `BlitzScorers.cs` (`Source::read` only).
- **When it shows:**
  - Owner decision (2026-12-15): half-time card as the intermission card is settled.
  - Hidden in Exhibition (`mode == 2`, verified live), Luca story match (`story <= 582`), tutorial (`FLAG_TUTORIAL` / `mode == 3`), main stadium menu / standings / bracket / prizes / team data (`0..=15`, `135`), half-time/bye blank transitions (`e05f42cac`), outside blitzball, FMVs (`_state.Movie`), and the Esc menu (`BaseWindowsHidden` / `BlitzCards.Cover`).
  - Settings › Mods toggle removes and restores the window live (verified on `x-left`) and clears/restores the half-time card section (verified in EditMode).
- **Layout judgment:**
  - In `match-16x9-remastered.png`, the window sits at the bottom immediately left of the TIME/score strip (`win=(864,730,198x154)`, `time=(1072,698,528x203)`). That is the right corner/placement: the entire right edge is already occupied from top to bottom by the top-right stat rows (0–33.6%), FFXU's `BlitzRadar` (34–77%), and the bottom-right TIME/score strip (77.5–100%). Placing Top Scorers immediately left of the TIME/score strip keeps it in the bottom-right region, clear of radar, TIME/score, bottom-left minimap, `"Ropp catches the ball!"` subtitle, play menu, and tech card across 4:3, 16:9, and 21:9 at FFXU's UI scale range (`100%`–`162%`, panel scales `0.8`–`1.3`).
  - Half-time card stays cleanly below `LF Tidus`'s native stats behind a hairline divider and is now clamped inside the viewport across 4:3, 16:9, and 21:9 at UI scales 1.0–2.0 (`30a883ade`).
- **Mod API 21 & Cost:**
  - Read-only tables (`ReadOnly` on `scorers()`, `rows`, and each `rows[i]`), `UiCall` budget + 4-section cap, API ≤ 20 isolation, older mods load, hot reload cleans up without leaking.
  - Native reads run only at the 30 Hz game-update boundary (`s.Update != _lastUpdate`) with zero heap allocation (`BLTZ_FLAG` fast-path outside blitz). `BlitzScorers.Decode`, `ModWindows.AvoidAnchored`, and cached `ffxu.blitz.scorers_version()` allocate zero bytes in steady state.
  - **Live A/B cost on `x-left` (`--exclusive`, Vulkan, map 62 Round 2 League, head `8076c9566`, run `20261215-185155-223156`, 8s per phase):**
    - `GPU during the run: others 0.6% on average, 1.1% at most (18:52:01 gnome-shell:1.1), over 55 samples; GPU busy 61% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 27% on average, 34% at most`
    - **mod-on** (`n=2189`): main-work `mean 3.3654 / p95 5.6196 / p99 6.4576 ms`; render `mean 0.9376 / p95 1.2947 / p99 1.5025 ms`; GPU `mean 2.5327 / p95 3.6203 / p99 3.6746 ms`; GC `2322.5 B/frame` (live match activity during the 8s window).
    - **mod-off** (`n=2380`): main-work `mean 3.1011 / p95 5.5932 / p99 6.3755 ms`; render `mean 0.8648 / p95 1.1800 / p99 1.3856 ms`; GPU `mean 2.3637 / p95 3.5892 / p99 3.6358 ms`; GC `1235.9 B/frame`.
    - Main-work p95 delta is `+0.026 ms` (within live-match noise).

## Pictures (all visually inspected)

- **Lane's 11 shots (`.scratch/blitz-top-scorers/shots/`):** Verified all 11 match the lane's report; inspection of `shots/halftime-16x9-remastered.png` identified the 17px-row / 15px-subhead font-size inversion fixed in `30a883ade`.
- **Review's 11 shots at `8076c9566` (`.scratch/blitz-top-scorers/review-shots/`, untracked):**
  - `match-16x9-remastered.png` / `match-16x9-classic.png` (1280×720): Round 2 League match (`clock 00:02`, `0-0`), `Top Scorers · League R2` (5 rows) sits cleanly left of the Besaid Aurochs crest / TIME strip (`win=(864,730,198x154)`, `hitRadar=False hitTime=False`), clear of radar, TIME/score, and `"Ropp catches the ball!"`; Classic switches cleanly to square dark white-rimmed window chrome.
  - `match-21x9-remastered.png` / `match-21x9-classic.png` (1680×720): Ultrawide 21:9 match in both looks (`win=(1114,730,198x154)`, `time=(1322,698,778x203)`, `hitRadar=False hitTime=False`); clean clearance on both looks.
  - `halftime-16x9-remastered.png` / `halftime-16x9-classic.png` (1280×720): Round 2 half-time Set Mark card (`LF Tidus` + 8 stats, hairline divider, 15px bold `Top Scorers · League R2` subhead, 5 compact 14px scorer rows cleanly below); crisp hierarchy and clear of Set Mark list and help text in both looks.
  - `halftime-21x9-remastered.png` / `halftime-21x9-classic.png` (1680×720): Ultrawide 21:9 half-time card in both looks, cleanly inside the open right quadrant of the 16:9 frame.
  - `mods-page-on.png` / `mods-page-off.png` (1861×1024): Settings › Mods showing `Blitzball top scorers 1.0.0` enabled by default (`5 of 9 mods running`), toggled off (`4 of 9 mods running`), and verified window hides/restores live.
  - `exhibition-hidden.png` (1280×720): Exhibition match (`clock 00:02`, `0-0`, Ropp holding the ball) with `scorers.Active=false` and no Top Scorers window anywhere on screen.

## Checks

- `tools/native.sh clippy` — **PASS** (0 warnings).
- `tools/native.sh test` — **PASS** (859 passed, 0 failed, 4 ignored, 0 game-gated tests skipped).
- `tools/native.sh build linux && tools/native.sh install-unity linux` — **PASS** (`nm -D` and `cmp -s` confirmed identical `libffx_unity_core.so` exporting `ffxu_blitz_scorers` installed and bundled in the Linux player).
- `tools/unity.sh check` — **PASS** (`FFXU compile ok`, at `8076c9566`).
- `tools/unity.sh test EditMode "Blitz|Modding|ModWindows|HudAvoid|LuaApi"` — **PASS** (280/280 passed, 0 failed, 0 skipped, at `8076c9566`).
- `tools/unity.sh build linux64` — **PASS** (`Succeeded (0 errors)`, at `8076c9566`).
- Live on `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-top-scorers-review`):
  - `--selftest-blitz-scorers=make-save` (`20261215-184714-96996`, devsave 82) — **PASS** (exit 0, 0 log-scan errors; temporary `league-r2.ffx` deleted on cleanup).
  - `--selftest-blitz-scorers=league --scorers-cost=8` (`20261215-185155-223156`, `--exclusive`, Round 2 save pack) — **PASS** (exit 0, 0 log-scan errors; match + half-time + 16:9/21:9 × Remastered/Classic + Mods toggle + A/B cost).
  - `--selftest-blitz-scorers=exhibition` (`20261215-184715-97112`, devsave 82) — **PASS** (exit 0, 0 log-scan errors).
  - `tools/xleft.sh --host x-left sweep 7 15 27` — **PASS** (`7: 9.337`, `15: 6.893`, `27: 6.681`; 3/3 exact map/update matches, 3/3 within 12/255).
- `python3 -I tools/check-privacy.py` — **PASS** (`privacy: clean` before every commit).
- Cleanup: ran `clean --all` on both `x-left` (removed 514M including `league-r2.ffx`) and `x-boss`; removed temporary `.scratch/xleft/`, `.scratch/sweep/`, and `unity-*.log`/`.xml`.

## Follow-ups

- `ModRuntime._blitzPlayerNames[0]` caches Tidus's resolved name per language; if a player loads a second save in the same session where Tidus was renamed differently, the cached string stays stale until language changes (native `blitz.rs` already refreshes on `SAVE_CHR_NAMES` changes, so checking a small name-epoch or clearing `_blitzPlayerNames` on save load would cover renamed-Tidus save switches).
- Live screenshots exercised Spira League Round 2 (devsave 82 starts with a fresh league; Yevon Cup tournament, overtime goal folding, and in-match live goal increments are covered by native/EditMode unit tests and script disassembly, not a separate live tournament save).
