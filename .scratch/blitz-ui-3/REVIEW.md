review blitz-ui-3: land with follow-ups
a352f553

# Review: B180 blitz-ui-3

Merged `ffxu-dev` (`87cf3434`, B181 battle-visuals-2) at `72ecf7ca` before auditing and testing. Five review fix commits landed on `lane/blitz-ui-3` (one per finding), each with tests and live verification.

## Findings & fixes

1. **[HIGH, fixed in `f69c343a`] `bltz0200` Set-Up HP read `v62` (next EXP) instead of `v60`, and Tidus/Wakka rendered as `#0`/`#1`.**
   - `native/ffx-unity-core/src/blitz.rs:135`, `native/include/ffx_unity_blitz.h:80`: `bltz0200` draws next EXP from `v62` and HP from `v60`. The lane's pictures showed `HP 21` for Tidus (actual 166 HP; 21 was `13/21 EXP`) and `HP 5` for Datto (actual 90 HP). Changed `setup::STATS[0]` to `60`.
   - `native/ffx-unity-core/src/blitz.rs:857-965`, `native/ffx-unity-core/src/abi/blitz.rs:47-55`: Macro dictionary 26 stores Tidus (0) as `[0x13, 0x30]` and Wakka (1) as `[0x13, 0x34]`, which stripped to empty and showed `LF #0` in `after/110-menu-msg37.png`. `dictionary_text` now expands `[0x13, 0x30+id]` from `SAVE_CHR_NAMES` (`0x01132ddc`), `refresh_names` tracks Tidus's 20-byte slot with zero heap allocation on steady updates and runs inside `catch_unwind`, and `ffxu_blitz_name` copies directly via `copy_name` without allocating a `Vec`. Added unit tests (`the_team_menus_read_stats_players_and_marks`, `dictionary_text_expands_tidus_and_wakka_from_save_names`).

2. **[MEDIUM, fixed in `685cb914`] `MessageView.Layout` emitted spurious `RowLines` on blank trailing lines.**
   - `unity/FFXUnity/Assets/FFXU/Runtime/UI/MessageView.cs:329-363,1135`: A census across all 482 event/battle message tables (20,244 EN / 20,400 JP messages; 1,578 EN / 1,551 JP non-blitz choice messages) found 19 EN cloister/dialogue choices (`\n{09:30}`) and 67 JP menus (`\n\u3000\u3000`) where `Layout` allocated `RowLines` despite zero non-blank extra lines, which also disabled `SetCells` on JP grids (`luca0600 msg 149`). Only emit `RowLines` when an extra non-blank line or out-of-range mark exists, and pass `RowLines.Text.Length` to `UsesGamePitch`.
   - Remaining non-blitz diffs in the census are all genuine fixes: 276 Save Sphere messages separating the greyed unselectable `Play blitzball` / `Board airship` line from the clickable row, 4 multi-column "Wait Count" menus (`lchb0500` etc.), and 24 trailing-`{07:xx}` cleanups. Added `BlankTrailingLinesAfterRowMarksDoNotEmitSpuriousRowLines`.

3. **[HIGH, fixed in `ee895f3d`] `BlitzCards` "Mark:" card overlapped the `"Mark:"` choice window, ignored Classic look, showed non-pass/shoot techs greyed out, and hashed 1/3 of setup stats.**
   - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Blitz/BlitzCards.cs:99-195`, `ffxu.uss:260-266`, `Ui.cs:517-581`: In the lane's `after/b-115..117-size-mark-*` pictures, `_setup` at `(0.60, 0.30)` sat directly over `マーク相手` rows 3-6 and clipped the bottom help text. Moved `MarkMessage` (msg 39) to the empty bottom-left panel `(0.025, 0.56)` while keeping `SetMarkMessage` (msg 37) at `(0.60, 0.28)`.
   - Added `.blitz-card-classic` synced per frame via `BlitzCards.Cover` (F7 updates cards immediately like `BlitzRadar`).
   - Filtered `RenderTechs` to `(flags & (TechShoot | TechPass)) != 0` so tackle/passive techniques (e.g. Venom Tackle, Hi-Risk) aren't listed greyed out on Action Commands; hashed all 128 `Setup` stats (`i++`); removed unused `_sb`. Added `BlitzCardsPlaceMarkClearOfChoiceWindowAndFollowClassicLook`.

4. **[LOW-MEDIUM, fixed in `4d3c9c24`] Mod API 7 omitted `holder_hp`/`techs` when `TechCount == 0` and emitted `ball` without `FlagBall`.**
   - `unity/FFXUnity/Assets/FFXU/Runtime/Modding/ModHost.Api7.cs:41-47`, `ModHost.cs:60-64`: Exposed `holder_hp` and an empty read-only `techs` table whenever `s.HolderIsOurs && !s.Tutorial` (matching `docs/modding.md`), guarded `ball` on `s.HasBall`, and fixed the misplaced XML doc comment above `ReadFireState`. Extended `Api7ReadsTheBlitzMatchAndTeamMenusReadOnlyAndAnApi6ModHasNoBlitz`.

5. **[Self-test, added in `a352f553`] Live capture of equipped techniques.**
   - `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/BlitzSelfTest.Menus.cs:31,154-171`: Added `_techEquippedShot` so `--blitz-menus` captures a live equipped-technique card once `state.TechCount > 0` (Tidus with Sphere Shot in devsave 24).

## Audit summary

- **Native safety & layout:** Read-only guest memory reads; all 800 bytes of FXBZ v2 match across `ffx_unity_blitz.h`, `blitz.rs`, and `BlitzState.cs`; `ffxu_blitz_state` and `ffxu_blitz_name` are wrapped in `with_game` (`catch_unwind`), bounds-checked, zero allocation after warm-up, and read one byte (`BLTZ_FLAG`) outside blitz events. `nm -D` confirms `ffxu_blitz_name` and `ffxu_blitz_state` exported.
- **Shared `MessageView` / `MenuList`:** `RowCells` and `AlignBody` are gated on `blitz` / `w.Pitched`. Full 482-table EN/JP census verified zero regressions. Four non-blitz New Game choice windows (`--selftest-message-fade`: Sphere Grid, Sphere Grid confirm, Soundtrack, Soundtrack confirm) captured on `ffxu-dev` (`d0476640`) vs `lane/blitz-ui-3` (`a352f553`) were pixel-for-pixel identical (`mean_abs_diff=0.0000`, `max_diff=0.0`, `0.0000%` pixels changed).
- **Radar, cards, Mod API 7, IL2CPP:** `FacingSmoother` steps on `Time.unscaledDeltaTime` at `Rate=30/s` (smooth at ×1/×2/×4); zero GC per frame in steady state; nothing drawn outside a match/team menu; Classic look verified on both radar and cards; Mod API 7 is read-only with `Budget.Charge(128)`; IL2CPP-safe (no reflection or dynamic codegen, plain Cdecl `DllImport`).

## Pictures inspected

- **Lane pictures (`.scratch/blitz-ui-3/after/`):** Confirmed pass ring (`024..026`), Set Techs grid + cursor (`b-098..100`, `104`), Assign Positions alignment (`b-070`, `b-085`), and spotted the bugs fixed above (`110`: `LF #0` / `HP 21`; `112`: `HP 5`; `b-115..117`: Mark card covering `マーク相手`; `016` / `b-116`: Remastered glass cards in Classic look).
- **Review pictures (`.scratch/blitz-ui-3-review/after/` & `nonblitz-{before,after}/`):**
  - `132-menu-msg37.png`, `134-menu-setmark-hover-c1.png`: Tidus shows `LF ぅずさてつ` with `HP 166`, Datto shows `RF ダット` with `HP 90`.
  - `137..139-size-mark-*`, `144-menu-mark-moved-c1.png`: Mark card sits cleanly in the bottom-left panel with zero overlap against `マーク相手`, 2D stats, or bottom help text at 16:9 and 21:9, in both Remastered and square Classic styles.
  - `186..188-size-techcard-equipped-*`: Live Tidus Action Commands (`163 HP`, plain shot `11 HP`) with `Techniques 163 HP / スフィアシュート Shoot | 101 HP` in both Remastered and square Classic looks at 16:9 and 21:9.
  - `032-size-techcard-1920x1080-classic.png`: Square Classic style on unequipped card matching Classic radar.
  - `nonblitz-before/choice1..4.jpg` vs `nonblitz-after/{0170,0270,0365,0460}.jpg`: All 4 non-blitz choice windows identical (`0.0000` diff).

## Checks

- `tools/native.sh clippy`: 0 warnings.
- `tools/native.sh test`: 455 unit tests + integration tests PASS (`0 skipped`).
- `tools/native.sh build linux && tools/native.sh install-unity linux`: built & installed; `nm -D` exports `ffxu_blitz_name`, `ffxu_blitz_state`.
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Blitz|Modding|Message|MenuList"`: 202/202 PASS (0 failed).
- `--blitz-menus` tour on x-boss (devsave 24, 1920×1080 + 2560×1080, both looks): PASS (`room 62 played, room 212 shown 2x (half-time + results), field control back in room 0`), 0 log errors; kickoff facings exact (`0=0/0 ... 5=90/90 ... 13=-90/-90`); arrow lag 795/22,693 frames > 30° during snap turns at ×4 match speed; live equipped tech card logged `holder 0 hp 163 pass 4 shoot 11 techs 1: Techniques 163 HP / スフィアシュート Shoot | 101 HP`.
- `tools/xleft.sh sweep 7 15 27` (x-left): 3/3 PASS, exact map/update matches, all within 12/255 (median 6.897, worst 9.285).
- `python3 -I tools/check-privacy.py`: clean.

## Owner check (next build)

1. **Pass target:** In a match, open Pass — a green double ring highlights the teammate the pass cursor is on and follows it.
2. **Techniques:** With Sphere Shot / Jecht Shot equipped on Tidus, open Action Commands — the Techniques card lists equipped pass/shoot techniques with their total HP cost (greyed when unaffordable) and switches to square Classic framing with F7.
3. **Radar facing:** Kickoff arrows match player facings; passes and sharp turns rotate smoothly.
4. **Set Techs:** All technique columns display with the gold focus edge following keys, pad, and mouse hover.
5. **Set Mark & Mark:** Hovering a player (including Tidus/Wakka) shows their real name and real HP/stats; on "Mark:", the EN/AT comparison card sits in the bottom-left panel clear of the opponent list, highlighting the hovered opponent in both Remastered and Classic.
6. **Assign Positions & non-blitz menus:** Placed players stay aligned with remaining rows with no overlap; Save Spheres keep greyed-out options on their own non-clickable line; other choice windows are unchanged.

## Follow-ups

1. When hovering an opponent on `"Mark:"` who has a learnable technique (e.g. Graav), the game's bare `w0` tech line appears at the top of the bottom-left panel behind the `"Mark:"` comparison card; nudge the card down slightly when `w0` is open in msg 39.
2. Set Techs grid cell text sits near the top of its row box (pre-existing vertical alignment gap noted by the lane).
