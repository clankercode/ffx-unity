ready 4377c9f22

# B439 yuna-wedding-outfit: report

Branch `lane/yuna-wedding-outfit`, one code commit (4377c9f22) on top of ffxu-dev 2b547323e.

## What changed and why

- **Settings row.** Yuna's outfit row now offers three choices: FFX / FFX-2 / Wedding dress. The stored ids are `""`, `"x2-gunner"` and `"wedding"`. Old settings files read back unchanged.
  - Each button now carries its own availability (`PcMenuChoiceRow.ChoiceAvailable`, USS class `pc-choice-unavailable`). Before, the whole row greyed out.
  - Without `FFX2_Data.vbf`, only the FFX-2 button greys out; arrow-key steps skip it and clicks on it do nothing. The note "FFX-2 data not found" shows only while FFX-2 is the chosen value.
  - Wedding needs no FFX-2 data: its models ship with FFX.
  - The description names all three choices. `--yuna-outfit=ffx|x2|wedding` is accepted.
- **Models.** `ModelDetailSettings.ResolveModel` maps Yuna's normal models as follows. Story outfits keep their own models.

  | Yuna's model | Remastered | Classic |
  |---|---|---|
  | c002 | c121 (HD) | c043 (standard) |
  | c102 | c121 | c121 |

- **Swap path.** The wedding models use the same canonical retarget that FFX-2 uses (`IsCanonicalSwapModel`), so they appear wherever the FFX-2 swap applies: field, battle, summons, cutscenes, party picker and status page (`StateView3D`, `PartyPickerStage`). This keeps Yuna's motion, cloth, face and staff. Yuna's battle idle and staff are kept in battle.
- **Blink.** `ProceduralBlink` drives c121's own Eyelid.L/R lids (elements 129 and 131).
- **Self-tests.**
  - `ModelDetailSelfTest --md-check-settings` checks each button: FFX and wedding are always available; FFX-2 is available exactly when the archive exists. Rikku's row is greyed without the archive.
  - The battle rule accepts any canonical swap model.
  - `OptionsPanel.TryChoiceAvailableForTest` was added for the self-test.
- **Docs.** ModelDetail README section "Character outfits (lanes B302, B439)" and a `docs/dev-tools.md` "Character outfits" section.

**Correction to the brief: "c122" is wrong.** c122 (HD) and c044 (standard) are Seymour's wedding robes. Yuna's wedding dress is c121 (HD) and c043 (standard). The lane uses c121/c043.

**Why not Lua:** there is no Lua or settings API for outfits or model swaps. The choice is a built-in settings row resolved in C# at model load. A mod API for outfits would be a separate lane.

## Brief items

| Brief item | Result |
|---|---|
| Three-choice row with backward-compatible ids | done; test `OldSettingsFilesLoadUnchangedAndTheWeddingIdRoundTrips` |
| Wedding works without FFX-2 data; only FFX-2 greys out | done; tests `YunaRowHasThreeStatesAndOnlyFfx2NeedsTheArchive` and `AnUnavailableChoiceIsGreyedSkippedAndNeverPicked`; live `settings-nox2` PASS |
| Description names all three; CLI accepts `wedding` | done |
| Swap everywhere FFX-2 swaps, both looks | done: field, battle, summon, cutscene, picker and status, all live PASS |
| Story outfits keep their models; wedding scenes are a no-op | done; test `WeddingDressResolvesPerContextWithoutTheX2Archive` |
| Motion, cloth, face, staff | done; canonical retarget, c121 blink, staff kept (test `WeddingDressUsesYunasBattleIdleAndKeepsHerStaff`); see follow-ups on cloth |
| 0 B/frame from the swap | test `WeddingSwapResolvesEveryFrameWithoutAllocating` |
| Tests fail first | Not shown. No failing ("red") run of the 7 new tests was kept. They target behaviour the base branch lacks (the `"wedding"` id, per-button availability), so on ffxu-dev they would fail or not compile, but no log proves it. |
| Cost in battle against FFX Yuna | table below |
| FFX-2 skirt (B438) | not touched |

## Tests

- `tools/unity.sh check`: FFXU compile ok, exit 0 (`logs/check1.log`).
- Filtered EditMode, re-run after the last code change: 479 total, 470 passed, 0 failed, 9 skipped (`logs/tests2.log`).
  - Filter: `ModelDetail|Outfit|X2|Retarget|Cloth|Drape|PartyPicker|Portrait|OptionsPanel|PcSettings|OptionsButtonRow|SettingsChoiceGroups|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`.
- 7 new tests:
  - ModelDetailTests: 5
  - OptionsButtonRowTests: 1
  - PartyPickerTests: 1
- Sweep `7 15 27` on x-left: 3/3 PASS, checkpoint matched (exact). Mean RGB difference 6.9 median, 9.3 worst.

## Live runs

Developer saves only: 105, 12 and 52. All runs used `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/yuna-wedding-outfit` and `nice -n 15`, one player at a time. x-boss was used because x-left has no `FFX2_Data.vbf`, and the FFX-2 comparison runs need it. 24/24 PASS.

**Batch 1** (x-boss, devsave 105):

| Look | Outfit | Field (`--md-walk`) | Victory (battle 34,0,0) | Notes |
|---|---|---|---|---|
| Classic | FFX | c002 | c002 | cloth 17/17 surfaces matched |
| Classic | FFX-2 | x2_c001 | x2_c001 | |
| Classic | Wedding | c043 | c043 | 150-frame walk clip |
| Remastered | FFX | c002 | c002 | |
| Remastered | FFX-2 | x2_c001 | x2_c001 | |
| Remastered | Wedding | c121 | c121 | turn and hit stills too |

**Batch 2** (x-boss):

| Run | Save | Result |
|---|---|---|
| Settings, with FFX-2 data | 105 | FFX, FFX-2 and wedding buttons all available |
| Settings, no FFX-2 data | 105 | FFX and wedding available, FFX-2 greyed; Rikku's row greyed with "FFX-2 data not found" |
| Party picker, FFX / FFX-2 / wedding | 105 | PASS, both looks |
| Status page, wedding | 105 | PASS |
| Summon bench (`--battle=34,0,0 --party=01000405ff020306`, 240-frame clip) | 12 | PASS, 284 fps; wedding dress shown during the summon |
| Cutscene kami01 (cutscene-smooth) | plan 52 | 60.1 fps; work 6.34 / 7.78 / 10.74 ms; GPU 1.04 / 1.55 / 1.72 ms |
| Cutscene kami01 (model-detail) | 52 | c002 drawn as c121 (14,659 vertices); log line "c121 blinks with 2 lid(s)" |
| Leak (`--md-room-leak=20 --md-leak-swap-x2`) | 105 | PASS; meshes 235→245, flat from step 10 to 20; managed memory −1020 KB |

**Cost**

Battle 34,0,0, Remastered, devsave 105, x-boss. Times are in ms, shown as mean / p95 / p99.

| Yuna | Main-thread work | Render thread | GPU | fps | Draws |
|---|---|---|---|---|---|
| FFX | 4.02 / 5.75 / 6.58 | 0.98 / 1.29 / 1.62 | 1.11 / 1.64 / 1.79 | 240.8 | 734 |
| Wedding | 4.42 / 6.19 / 7.67 | 1.00 / 1.35 / 1.86 | 1.36 / 1.85 / 2.07 | 219.3 | 682 |
| Wedding − FFX | +0.40 / +0.44 / +1.09 | +0.02 / +0.06 / +0.24 | +0.25 / +0.21 / +0.28 | | |

The cost comes from the denser HD mesh plus cloth. It is in line with the FFX-2 swap.

## Pictures

All paths are under `.scratch/yuna-wedding-outfit/`.

- `stills/` (40 PNGs):
  - Field: `field-{cla,rem}-{ffx,x2,wedding}-{full,c002-body,c002-face}`.
  - Battle: `battle-{cla,rem}-{ffx,x2,wedding}-victory`, plus `battle-rem-wedding-turn` and `battle-rem-wedding-hit`.
  - Menus: `menu-picker-{rem,cla}-{ffx,x2,wedding}`, `menu-status-{rem,cla}-wedding`, `settings-with-x2`, `settings-no-x2`.
  - Cutscene and summon: `cutscene-kami01-wedding-body`, `cutscene-kami01-wedding-face`, `summon-wedding`.
  - `contact-sheet.png` puts all of them on one page.
- `clips/` (60 fps):
  - `rem-wed-field-walk.mp4`
  - `cla-wedding-field-walk.mp4`
  - `summon-wedding.mp4`
  - `cutscene-wedding-kami01.mp4`

## Follow-ups

1. Wedding cloth relies on gravity drape. No authored cloth surfaces matched: 0 of 2 on c121 and 0 of 5 on c043. The skirt hangs and moves, but less than FFX Yuna's 17/17. This belongs with the B438 costume-cloth class.
2. c043 (the Classic wedding model) has no eyelid geometry, so wedding Yuna does not blink in Classic. c121 does blink.
3. The leak test shows a one-time +10 meshes per outfit model the first time it loads, then stays flat. This is expected, but worth noting.
4. The `--md-low-hp` battle self-test is fragile on devsave 105: Rikku (360 max HP) can be KO'd first. I used `--md-victory` instead. The self-test needs a sturdier party.
5. In the kami01 cutscene-smooth clip Yuna is small in the wide shot. The model-detail stills give the close look.
6. The staff tassel shows the same behaviour on FFX Yuna, so it is not a wedding-dress issue.
