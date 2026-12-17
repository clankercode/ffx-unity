ready 7ffed0488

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
