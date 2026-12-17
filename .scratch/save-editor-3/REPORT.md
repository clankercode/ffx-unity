ready 21e5d2677 (the REPORT-and-pictures commit follows this one; the branch tip lands both)

B499 save-editor-3 (save-editor gear slice, API 43): LANDED-CANDIDATE on lane/save-editor-3.

## What is in the branch

- API 43 (`ModHost.Api43.cs`, ModManifest.CurrentApi handled by the merged ffxu-dev tip 46 with B499 named in the
  comments): read-only `ffxu.save.gear()` (rows with name/owner/equipped_by/abilities/valid_ability_ids/ability_names)
  and the cheat-gated edit calls `ffxu.cheats.save_set_gear_ability`, `save_clear_gear_ability`, `save_set_gear_slots`
  through the native rules in `native/ffx-unity-core/src/save_editor/gear.rs` (valid-ability list from the game's
  kaizou table, slot-count rule never below the abilities present, empty-slot refusals, wearer stat rebuild
  MsSetSaveParam). No new ffxu_* exports (gear reuses SaveEditorApply).
- Bundled Save Editor mod: the gear window (list, edit view, valid-ability cards, slot/counts tabs, Clear),
  hot-reloadable Lua in `StreamingAssets/mods/save-editor/main.lua`.
- EditMode `SaveEditorGearTests` (fail-first, gate, read tables, typed queue, refusal toasts, window).
- Live self-test `--selftest-save-editor-gear --devsave=108 --mods`.

## Verification (all commands run in the worktree)

- EditMode filter `SaveEditorGear`: 7/7 PASS (`.scratch/unity-EditMode.M4c9ke7o.xml`).
- linux64 player build: `tools/unity.sh build linux64` EXIT=0, 0 CS errors (builds 3 and 4 logs).
- Post-merge union EditMode `SaveEditor|Modding`: 336/336 PASS, exit 0 (`.scratch/unity-EditMode.JBFdXsP1.xml`).

## Commit under test + live run (per the lead's ask)

- Commit **660f53821** ("self-test accepts the first ability the rules let in; slot-0 sentinel handled"): the player
  was rebuilt from that clean commit, synced to x-boss and re-run.
- Live run **x-boss `.scratch/20261217-214312-1181424`** (commit label in the sync log: 660f53821's binary): exit 0,
  log-scan clean, and **PASS** — Caladbolg (4/4 abilities) replaced 'Magic Counter' in slot 4 with
  'Strength +3%' (0x8062) through the window (Clear button, valid-ability card click), wearer stats sound after the
  game's rebuild (HP 4420/4420, Strength 55), saved in game, reloaded from that save (ability, name record 20480 and
  stats all stayed), and 'Magic Counter' was put back in slot 4 afterwards. Run folders cleaned from both boxes
  (x-boss 358M removed; x-left had nothing).
- ffxu-dev merged into the lane at **7ffed0488** (6 conflicts resolved: CurrentApi stays 46, B499's 43 named in the
  ModManifest comment and the two API-version test messages; docs/modding.md keeps both the API 43 and API 46
  sections).

## Follow-ups (none blocking)

- The live self-test no longer requires a stat-moving ability: no weapon auto-ability moves field stats in FFX; the
  pass criteria are the set itself, stats sound, and save+reload persistence. Docs updated to match.
- Save-editor slice 4 (items, key items, primers) and slice 5 (blitzball) remain separate lanes.

## Merge of ffxu-dev (B518 save-editor-5 3182e5ec6 + macalania-flora d657b0095) — commit 818a7058b

- Merged ffxu-dev into lane/save-editor-3 keeping both sides in all 12 conflicted files; the gear slice stays
  **API 43** semantics and `CurrentApi` is now **47** (B518's blitzball), with B464 taking 48 and B400 taking 49 next.
- `mod.toml`: `api = 47`; description mentions both the equipment/auto-ability slice and the blitzball slice; header
  comment "slices 1, 2, 3, 4 and 5".
- `native/ffx-unity-core/src/save_editor.rs`: the SaveEdit enum, parse arms and apply arms keep the gear variants
  (SetGearAbility/ClearGearAbility/SetGearSlots, /// Slice 3 (B499) docs) AND the blitz variants (SetBlitzLevel/
  SetBlitzTechLearned/SetBlitzEquipped, /// Slice 5 (B518) docs); the `gear`/`blitzball` section arms both kept;
  `mod blitz; mod gear;` both present.
- `ModHost.Api12.cs`: MaxActions comment notes 40 since lanes B499 and B518.
- `ModHost.Api26.cs`: both `Api >= 43` and `>= 47` service/cheat wiring; CopyIfPresent keeps the gear fields
  (name_record, armor, index, ability_before/after, equipped_by) and the blitz fields (player, level_before/after,
  tech, tech_before/after) with `// both lanes: slot counts`; summaries arm both SaveGearSummary and SaveBlitzSummary.
- `ModRuntime.cs`: interface list unions both IModGearNames and IModBlitzTechNames; GearName and ResolveBlitzTechName
  both kept.
- `docs/modding.md`: the Save Editor intro names both **Equipment & Auto-Abilities** (API 43) and **Blitzball:
  Players & Techs** (API 47); the API version 43 section sits back in number order (…42, 43, 46, 47); both
  save-editor rows kept.
- Tests pinned at the merged API 47 (merge follow-up 727c1c585 pins SaveEditorGearTests' LoadBundled): sections 10
  (slice 2's "attributes" etc. + slice 3's "gear" + slice 5's "blitzball"), actions 34; fake services keep both
  GearJson and BlitzJson; CurrentApi messages name 43 (B499) and 47 (B518) in order.

## Stale gear presses act on the drawn ability slot (red a38751558 → fix b8485a726 → green)

- Found reviewing against B518's blitz fix: `draw_gear()` captures `index` when it draws, but the Clear-button
  closure and every ability-card `on_select` read the LIVE `gear.index`. A slot-tab pick sets `gear.index` and
  queues the redraw as a next-frame task, so a click on the still-shown widgets hits the old cards while acting
  on the new slot number.
- Red test `GearClicksBeforeARedrawActOnTheDrawnSlot` (SaveEditorGearTests, a38751558): click a slot tab, then the
  Clear button still on screen — with the bug it sends `{"op":"clear_gear_ability","slot":0,"index":2}` where slot
  1 was drawn. Verified red in `.scratch/unity-EditMode.H5FADobA.xml` (total 8, passed 7, failed 1, "Strings differ
  at index 44", Expected index 1 / But was index 2). The second half then answers the clear, re-picks tab 1, and
  clicks the still-drawn ability card, asserting the set goes to the drawn slot 2.
- Fix (b8485a726): the edit view's rendering and click closures use the draw-time captured `index` (same shape as
  B518's blitz handlers take their drawn player and slot); lines that SET gear.index stay. A comment explains the
  redraw timing. Remaining `gear.index` sites: open_gear set, draw_gear capture, tab on_click set, the comment.
- Green rerun `.scratch/unity-EditMode.Q5vS20wd.xml`: total 8, passed 8, failed 0 — including the new test.
- Live follow-up (21e5d2677): the gear self-test's step 5, 04d refusal toast and step-8 put-back relied on the
  same stale semantics (click a slot tab, wait 2 frames, click the still-shown widget — it acted on the live
  slot). After the fix they wait for the redrawn edit view instead: a new DrawnSlotRow helper looks for the
  highlighted "Ability slot N" row in the synced window (the redraw syncs a slice a frame) with a 6 s timeout
  and an explicit fail message. First post-fix live run on devsave 108 failed exactly this way (apply went to
  the drawn slot 1 while the check expected slot 4; `.scratch/xleft/20261217-234750-2383647.log`), before the
  self-test catch-up.

## Pictures (gear window, both looks, 1280x720 + 1920x1044)

- Re-taken from committed code (497cecd68 + merge 818a7058b + fix b8485a726 + self-test catch-up 21e5d2677) on
  x-boss, hidden, devsave 108 only, via `.scratch/save-editor-3/pic-runs-v2.sh`; 4 combos PASS (grep "PASS ("
  on each log), run stamps 20261218-001311/001416/001437/001458 (`.scratch/save-editor-3/stamps-v2.txt`).
- 28 stills in `.scratch/save-editor-3/pics/`: `rem-<size>-NN-*.png` and `cla-<size>-NN-*.png` for
  <size> = 1280x720 and 1920x1044, NN = 03-gear-list, 04-gear-edit, 04b-ability-cards, 04c-slot-count,
  04d-refusal-toast, 05-ability-set, 06-after-reload.
- The 04d stills all show the self-test's refusal toast fully opaque: "Save Editor: Caladbolg: ability slot 4
  empty" (Slot 4 tab active, "Ability slot 4 | empty" row), verified on-screen and by all four run logs' line
  `[mod save-editor] cheat save edit: Caladbolg: ability slot 4 empty`. Earlier runs (22:43 on 12-17) caught the
  new feed row mid-rise (PickupFeed SlideIn 0.18 s) — fixed by the 0.30 s hold in 497cecd68.
- The live self-test ends PASS on all four: "'Strength +3%' (0x8062) set in ability slot 4 of Tidus's
  'Caladbolg' (replaced 'Magic Counter' in place): save+reload kept it with the wearer's stats".
