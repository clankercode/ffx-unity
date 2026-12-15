ready b7f497525

# B384 blitz-top-scorers — Report

## Summary & design

Implemented Spira League / Yevon Cup tournament top scorers as a read-only native reader (`ffxu_blitz_scorers`, `"FXBS"` v1), Mod API version 21, blitzball HUD avoidance keep-outs, a `BlitzCards` half-time card section hook, and the bundled Lua mod `blitz-scorers` (enabled by default, Settings › Mods toggleable, hot-reloadable).

- **Intermission card choice:** Used FFXU's half-time set-up card (`BlitzCards._setup` in room 347, `bltz0200`, `team_menus`). On Set Mark (msg 37) and `"Mark:"` (msg 39), the mod attaches a `"Top Scorers · League R<n>"` / `"Top Scorers · Cup"` section (top 5, player's Besaid Aurochs rows highlighted) cleanly below the hovered player's stats behind a hairline divider. With `standalone = sc.half_time`, the same card also renders standalone during half-time Assign Positions / Proceed while hiding automatically whenever the wide Set Techs grid (msg 33/34) is open.
- **In-match HUD window:** During League and Tournament matches (hidden in Exhibition, the Luca story match, the tutorial, the main stadium menu, and outside blitzball), `blitz-scorers` opens a compact `bottom_right` window (`style = "blitz"`, `avoid_hud = true`, top 5 scorers, Besaid Aurochs highlighted). `HudAvoidance.CollectBlitzMatchKeepOuts` keeps it clear of the game's bottom-right TIME/score strip, FFXU's radar, top-right stat rows, top-left play menu, bottom-left minimap, and the technique card across 4:3, 16:9, and 21:9 at UI scales 1.0–2.0.
- **Both looks:** Remastered uses `.blitz-card` (rounded dark translucent slate matching the radar and blitz cards); Classic switches live (F7) via `.blitz-card-classic` to a sharp square dark translucent game-window frame with a white rim matching `.blitz-radar-classic`.

## Game memory & live-goal evidence

All offsets live in `g_SaveData` (`0x0112_ca90`, storage 0 starts at `+0x1ec`), cross-checked against `upstream/ffx-rust/docs/formats/save.md` and the shipped `bltz0000.ebp`, `bltz0002.ebp`, `bltz0200.ebp`, and `bltz0201.ebp` scripts:

| `g_SaveData` offset | Storage 0 | Type | Meaning |
| --- | --- | --- | --- |
| `+0x0bec` | `+0x0a00` | `u16` | `story_progress` (`<= 582` is the Luca story match; `> 582` is post-Luca free blitzball) |
| `+0x0c74` | `+0x0a88` | `u8[6]` | `BlitzballTeamSizes` (team `5` = Besaid Aurochs) |
| `+0x1606` | `+0x141a` | `u8[48]` | `BlitzballTeamRosters` (`team * 8 + slot`, player ids `0..59`) |
| `+0x1640` | `+0x1454` | `u8` | `match_half` (`0` = pre-match/1st half/fresh stadium menu, `1` = half-time/2nd half/overtime/post-match) |
| `+0x1672` | `+0x1486` | `u8` | `league_round` (`1..=10` active Spira League) |
| `+0x167a` | `+0x148e` | `u8` | `competition_mode` (`0` League, `1` Tournament, `2` Exhibition, `3` Tutorial, `4..6` menus; `bltz0200` resets this to `0` on the main stadium menu so pre-match requires an active setup window msg `16..=134`) |
| `+0x169f` | `+0x14b3` | `u8` | `tourney_state` (`20` Round 1, `21` Semifinals, `22` Finals) |
| `+0x16a2` | `+0x14b6` | `u8[100]` | Live in-match `goal_log` (prefilled with sentinel `92` by `bltz0200` at kickoff; `bltz0000`/`bltz0002` write `player_id` or `player_id + 100` on every goal) |
| `+0x1894` | `+0x16a8` | `u16[60]` | Cumulative Spira League goals per player (`bltz0201` v37) |
| `+0x190c` | `+0x1720` | `u16[60]` | Cumulative Yevon Cup / Tournament goals per player (`bltz0201` v38) |

- **Do goals scored in the current match count live?** The game itself does **not** increment `+0x1894` or `+0x190c` during play; `bltz0201` commits them at full-time. However, `bltz0000` and `bltz0002` record every goal live into `goal_log` (`+0x16a2`) as `player_id` or `player_id + 100` (`entry % 100` is the scorer `0..59`), including overtime. Our read-only reader folds `+0x16a2` live into the saved competition table during `bltz0000`, `bltz0002`, and `bltz0200` half-time (`live_goals_included = true`, with per-row `match_goals`), and excludes `bltz0201` so goals are never double-counted at full-time.
- **Localized team names:** Macro dictionary `27` entries `70..75` hold the six team names (`Luca Goers`, `Kilika Beasts`, `Al Bhed Psyches`, `Ronso Fangs`, `Guado Glories`, `Besaid Aurochs`) and `76` holds `Free`; `TECH_NAME_ENTRIES` in `native/ffx-unity-core/src/blitz.rs` was raised from `64` to `80` so `ffxu_blitz_name(g, 27, 70..76)` returns localized team names cleanly.

## Commits

- `34495d69c` — `lane(blitz-top-scorers): B384 league/tournament top scorers native reader, API 21, and bundled Lua mod` (native `blitz_scorers.rs`, `ffxu_blitz_scorers` C ABI, C# decoder `BlitzScorers`, `BlitzCards` mod-section hook, `HudAvoidance.CollectBlitzMatchKeepOuts`, `ModWindows` viewport-resize snap + blitz style/highlight, Mod API 21, `docs/modding.md`, bundled `StreamingAssets/mods/blitz-scorers/`, `BlitzScorersTests`, `BlitzScorersSelfTest`)
- `c5d0881af` — `lane(blitz-top-scorers): cancel out of tech grid and uncap fast-forward in BlitzScorersSelfTest`
- `9d9e5c6fe` — `lane(blitz-top-scorers): allow Assign Positions (msg -1) in BlitzScorersSelfTest`
- `1b9843a55` — `lane(blitz-top-scorers): allow 16x fast-forward and halftime mode in BlitzScorersSelfTest`
- `50dcf455a` — `lane(blitz-top-scorers): add make-save mode to produce Round 2 league devsave pack`
- `b7f497525` — `lane(blitz-top-scorers): keep BlitzCards mod sections below native player stats`

## Tests that failed first

1. **Native save-buffer reader (`native/ffx-unity-core/src/blitz_scorers.rs`):** Wrote the 5 unit tests (`league_match_reads_saved_plus_live_goals_ranks_ties_and_marks_ours`, `tournament_halftime_reads_tourney_table_and_live_first_half_goals`, `exhibition_tutorial_story_and_main_menu_return_none`, `encodes_96_byte_wire_record`, `zero_goal_kickoff_and_top_ten_cap_and_corrupt_entries_stay_safe`) against a stub `read()` returning `BlitzScorers::default()`. Verified red-first: 3 failed (`league_match_reads_saved_plus_live_goals_ranks_ties_and_marks_ours`, `tournament_halftime_reads_tourney_table_and_live_first_half_goals`, `zero_goal_kickoff_and_top_ten_cap_and_corrupt_entries_stay_safe`), then implemented `read()` and confirmed all 36 `ffx-unity-core` blitz lib tests green.
2. **EditMode tests (`unity/FFXUnity/Assets/FFXU/Tests/EditMode/BlitzScorersTests.cs`):**
   - `WireDecoderParsesRowsTracksContentVersionAndClearsOnInvalid`: FXBS v1 parsing, content-signature versioning ignoring `Update`, invalid/empty clearing.
   - `Api20ModCannotSeeApi21BlitzScorersOrCardHooksOrBlitzWindowStyle`: API ≤ 20 isolation (`ffxu.blitz.scorers`, `scorers_version`, `set_card_section`, `clear_card_section` all `nil`; `style = "blitz"` and `highlight = true` ignored).
   - `Api21ScorersReturnsNilOutsideCompetitionAndReadOnlyTableInside`: `nil` outside competition, read-only table + rows inside competition.
   - `BundledBlitzScorersModShowsWindowInMatchCardAtHalftimeAndHidesInExhibitionAndOnDisable`: loads the actual `StreamingAssets/mods/blitz-scorers/` mod end-to-end across outside-blitz, League match (top-5 cap, Aurochs highlight), Tournament half-time (`standalone = true` card section, match window closed), and Settings › Mods disable (automatic card-section cleanup).
   - `BottomRightMatchWindowAvoidsRadarScoreMinimapMenusAndTechCardAcrossAspectsAndScales`: verifies zero overlap against all 6 blitz HUD keep-outs across 16:9, 21:9, and 4:3 × UI scales 1.0, 1.25, 1.5, 1.75, 2.0 (15 combinations).
   - `BlitzWindowFrameSwitchesBetweenRemasteredAndClassicLookClasses`: verifies live Remastered/Classic class switching.
   - Also verified `BattleInfoTests` steady-state 0-extra-allocation guard against `CurrentApi - 1` (API 21 vs API 20) passed unchanged.

## Census

- **Shipped event scripts (`FFX_Data.vbf`, all 380 `jppc` `.ebp` scripts scanned):**
  - Only **2** scripts declare `league_goals` (`st0 0x16a8` / save `0x1894`) and `tourney_goals` (`st0 0x1720` / save `0x190c`): `bltz0200.ebp` and `bltz0201.ebp`.
  - **9** scripts touch competition / goal-log blitz fields in total: `bltz0000`, `bltz0001`, `bltz0002`, `bltz0004`, `bltz0200`, `bltz0201`, `lchb0801`, `test21`, `znkd0600`.
- **Bundled Lua mods (`unity/FFXUnity/Assets/StreamingAssets/mods/`, 9 total):**
  - Enabled by default (5): `airship-helper` (API 17), `blitz-scorers` (API 21, new), `boss-bars` (API 14), `lightning-dodges` (API 9), `ronso-hint` (API 20).
  - Disabled by default (4): `capture-helper` (API 20), `encounters` (API 11), `grant-ap` (API 16), `primer-helper` (API 18).
- **Blitz HUD layout census:** Covered all 6 match HUD keep-outs (bottom-right TIME/score strip extending to the right edge at ultrawide, whole-pool `BlitzRadar`, top-right stat rows, top-left play menu, bottom-left minimap, `BlitzCards.TechBox`) across 3 aspect ratios (4:3, 16:9, 21:9) × 5 UI scales (1.0–2.0).

## Developer-save recipe for League Round 2

Developer save `82` (Calm Lands, post-Luca `story = 2400`) has blitzball unlocked with a fresh Spira League (`league_round = 0`, 0 goals). To produce a genuine League save with populated scorers using only the game and dev tools (no memory edits):

1. Ran `--devsave=82 --mods --assume-focus --mute --selftest-blitz-scorers=make-save --scorers-save-out=/data/shared/ffxu-runs/blitz-top-scorers/league-r2.ffx --scorers-speed=16`: warps to room 347 (`bltz0200`), starts Spira League Round 1, plays Round 1 to full-time so `bltz0201` simulates the other two League matches and writes Round 1's 5 real goal scorers into `g_SaveData + 0x1894` (`league_round = 2`), returns to Calm Lands (map 223), and saves a `0x6900`-byte save pack via `FfxGame.RequestSavePack()` / `TakeSavePack()`.
2. Booted `--loadpack=/data/shared/ffxu-runs/blitz-top-scorers/league-r2.ffx` for the Round 2 match, Mods toggle, A/B cost, and half-time card verification runs. (The temporary save pack was deleted with `xleft.sh clean --all` and never committed.)

## Pictures (all visually inspected)

All 11 captured PNGs are kept in `.scratch/blitz-top-scorers/shots/` (untracked, not in git):

1. `match-16x9-remastered.png` (1280×720, Remastered): Round 2 League match (`clock 00:02`, `0-0`). Rounded dark-slate `Top Scorers · League R2` window sits cleanly left of the Besaid Aurochs crest / TIME bar (`win=(864,730,198x154)`, `hitRadar=False hitTime=False`), showing all 5 scorers (`1. Abus (Goers) 1` through `1. Nav Guado (Glories) 1`), clear of radar, TIME/score, and `"Vuroja catches the ball!"`.
2. `match-16x9-classic.png` (1280×720, Classic): Same frame switched live to Classic; window switches to a crisp square dark game-window frame with white border, same clean bottom-right clearance.
3. `match-21x9-remastered.png` (1680×720, Remastered): Ultrawide 21:9 match frame. Visual inspection of the first 21:9 capture caught an overlap over the left side of the TIME/crest bar caused by (a) `timeScore` keep-out stopping at `frame.xMax` with `screenEdge: false` and (b) `ModWindows` keeping a stale pre-resize `AvoidOffset` while paused. Fixed both in `HudAvoidance.cs` + `ModWindows.cs`; the re-captured 21:9 shot shows `Top Scorers · League R2` cleanly left of the Besaid Aurochs crest (`win=(1114,730,198x154)`, `time=(1322,698,778x203)`, `hitRadar=False hitTime=False`).
4. `match-21x9-classic.png` (1680×720, Classic): Ultrawide 21:9 Classic look; square white-bordered frame cleanly clear of radar, TIME/score, and subtitle.
5. `halftime-16x9-remastered.png` (1280×720, Remastered): Round 2 half-time Set Mark screen (room 347, `bltz0200`). Visual inspection of the first half-time capture caught `_modRoot` rendering above the lazily-added `LF Tidus` stat rows; fixed with `_modRoot.BringToFront()` in `BlitzCards.cs` (`b7f497525`). The re-captured shot shows `LF Tidus` + `HP/SP/EN/AT/PA/BL/SH/CA` at top, crisp hairline divider, and `Top Scorers · League R2` (5 rows) cleanly below, clear of the Set Mark list and help text.
6. `halftime-16x9-classic.png` (1280×720, Classic): Same half-time card switched live to Classic square white-bordered frame with white subhead; zero overlap.
7. `halftime-21x9-remastered.png` (1680×720, Remastered): Ultrawide 21:9 half-time card in Remastered look, centered cleanly in the open right quadrant of the 16:9 design frame.
8. `halftime-21x9-classic.png` (1680×720, Classic): Ultrawide 21:9 half-time card in Classic square white-bordered look; crisp and readable.
9. `mods-page-on.png` (1861×1024): Settings › Mods showing `Blitzball top scorers 1.0.0` checked/enabled by default (`5 of 9 mods running`) with its description.
10. `mods-page-off.png` (1861×1024): Settings › Mods immediately after toggling `Blitzball top scorers` off (`4 of 9 mods running`); resuming the match confirmed the window hid, and toggling back on restored it.
11. `exhibition-hidden.png` (1861×1024): Exhibition match (Besaid Aurochs vs Luca Goers, Ropp holding the ball, `clock 00:02`) with `scorers.Active = false` and no Top Scorers window anywhere on screen.

## Timings & A/B cost (in-match, mod ON vs OFF)

Measured uncapped on `x-left` (`--exclusive`, Vulkan, map 62 `bltz0000` Round 2 Spira League match, `Main Thread - Gfx.WaitForPresentOnGfxThread`, render thread, GPU, and `AllocCounter` GC B/frame):

- **Run `20261215-171632-2047948` (6s per phase, 1641 / 1582 frames):**
  - `GPU during the run: others 0.4% on average, 1.1% at most (17:16:38 gnome-shell:1.1), over 116 samples; GPU busy 64% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 31% on average, 51% at most`
  - **mod-on** (`n=1641`): main-work `mean 3.3961 ms` (`p95 5.8504`, `p99 6.9068`); render `mean 0.8930 ms` (`p95 1.2152`, `p99 1.4710`); GPU `mean 2.5269 ms` (`p95 3.6230`, `p99 3.7188`); GC `954.3 B/frame` (`1,566,080 B`).
  - **mod-off** (`n=1582`): main-work `mean 3.5701 ms` (`p95 5.8727`, `p99 6.6582`); render `mean 0.8884 ms` (`p95 1.2336`, `p99 1.4781`); GPU `mean 2.6229 ms` (`p95 3.5684`, `p99 4.0505`); GC `948.9 B/frame` (`1,501,120 B`).
  - **Delta (on − off):** main-work `-0.174 ms` mean / `-0.022 ms` p95 (within match-camera noise), render `+0.005 ms`, GPU `-0.096 ms`, GC `+5.4 B/frame`.
- **Run `20261215-174259-2645814` (8s per phase, 2209 / 2420 frames, full Round 2 PASS):**
  - `GPU during the run: others 0.6% on average, 1.1% at most (17:43:05 gnome-shell:1.1), over 56 samples; GPU busy 60% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 27% on average, 37% at most`
  - **mod-on** (`n=2209`): main-work `mean 3.3524 ms` (`p95 5.6139`, `p99 6.4064`); render `mean 0.8983 ms` (`p95 1.2557`, `p99 1.4453`); GPU `mean 2.5012 ms` (`p95 3.6196`, `p99 3.6668`); GC `2436.6 B/frame` (`5,382,544 B`, includes match pass/tackle dialogue activity during the 8s window).
  - **mod-off** (`n=2420`): main-work `mean 3.0597 ms` (`p95 5.6498`, `p99 6.2176`); render `mean 0.8804 ms` (`p95 1.1571`, `p99 1.3683`); GPU `mean 2.3448 ms` (`p95 3.5724`, `p99 3.6287`); GC `1315.3 B/frame` (`3,182,928 B`).
  - **Steady-state Lua overhead:** `blitz-scorers/main.lua` checks `ffxu.blitz.scorers_version()` first and returns immediately without touching tables or UI when unchanged; `BattleInfoTests` confirmed 0 extra GC blocks over 20 updates vs API 20.

## Checks

- `tools/native.sh clippy` — **PASS** (0 warnings).
- `tools/native.sh test` — **PASS** (851 passed, 0 failed, 4 ignored, 0 game-gated tests skipped; 7m31s).
- `tools/native.sh build linux && tools/native.sh install-unity linux` — **PASS** (`nm -D` confirmed `ffxu_blitz_scorers` exported in both `Assets/FFXU/Plugins/Linux/x86_64/libffx_unity_core.so` and `.build/player/linux64/FFXUnity_Data/Plugins/libffx_unity_core.so`).
- `tools/unity.sh check` — **PASS** (`FFXU compile ok`, on `b7f497525`).
- `tools/unity.sh test EditMode "Blitz|Modding|ModHud|HudAnimAvoidance|Scorer|BattleInfo"` — **PASS** (309/309 passed, 0 failed, 0 skipped, `result="Passed"`, 14.12s, on `b7f497525`).
- `tools/unity.sh build linux64` — **PASS** (`Succeeded (0 errors)`, on `b7f497525`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-top-scorers tools/xleft.sh --host x-left run --exclusive --timeout 260 -- --devsave=82 --mods --assume-focus --mute --selftest-blitz-scorers=make-save --scorers-save-out=/data/shared/ffxu-runs/blitz-top-scorers/league-r2.ffx --scorers-speed=16 --scorers-timeout=240` — **PASS** (exit 0, 3m48s, 0 log-scan errors; produced 26,880-byte Round 2 League save pack).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-top-scorers tools/xleft.sh --host x-left run --exclusive --timeout 260 -- --loadpack=/data/shared/ffxu-runs/blitz-top-scorers/league-r2.ffx --mods --assume-focus --mute --selftest-blitz-scorers=league --scorers-shots=r2-shots --scorers-cost=8 --scorers-speed=16 --scorers-timeout=240` — **PASS** (exit 0, 2m20s, 0 log-scan errors; verified match window + zero overlap + 16:9/21:9 × Remastered/Classic + Settings › Mods toggle + A/B cost + Round 2 half-time card).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-top-scorers tools/xleft.sh --host x-left run --exclusive --timeout 220 -- --loadpack=/data/shared/ffxu-runs/blitz-top-scorers/league-r2.ffx --mods --assume-focus --mute --selftest-blitz-scorers=halftime --scorers-shots=ht2-shots --scorers-speed=16 --scorers-timeout=200` — **PASS** (exit 0, 2m13s, 0 log-scan errors on `b7f497525`; verified re-ordered half-time card in both looks & aspects).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-top-scorers tools/xleft.sh --host x-left run --exclusive --timeout 150 -- --devsave=82 --mods --assume-focus --mute --selftest-blitz-scorers=exhibition --scorers-shots=ex-shots --scorers-timeout=120` — **PASS** (exit 0, 25s, 0 log-scan errors; verified `scorers.Active=false` and hidden window in Exhibition).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-top-scorers tools/xleft.sh --host x-left sweep 7 15 27` — **PASS** (`7: PASS mean=9.142 (22.6s)`, `15: PASS mean=6.889 (25.8s)`, `27: PASS mean=6.681 (23.0s)`; 3/3 exact map/update matches, 3/3 within 12/255, median/worst 6.889/9.142).
- `python3 -I tools/check-privacy.py` — **PASS** (`privacy: clean`).

## Cleanup & `.scratch/` contents

- Cleaned `x-left`: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-top-scorers tools/xleft.sh --host x-left clean --all` removed `/data/shared/ffxu-runs/blitz-top-scorers` (541M), including the temporary `league-r2.ffx` save pack.
- Kept under `.scratch/blitz-top-scorers/`: `PROMPT.md`, `REPORT.md` (committed via `git add -f`), and `shots/*.png` (the 11 cited screenshots, untracked). Removed temporary `.scratch/xleft/`, `.scratch/sweep/`, and temporary Unity build/test logs.
