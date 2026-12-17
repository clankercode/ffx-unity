ready 3dccd7bf1

B518 save-editor-5 (blitzball slice): blitzball section in the bundled save editor.
HEAD 3dccd7bf1 (ffxu-dev merged clean). Not done live before this report's final step; now verified live (below).

What changed
- Native `save_editor/blitz.rs`: read `blitzball` section (60 players, 6 teams Aurochs first then 0-4, free agents team 255; level, slots, slots_by_level, equipped [5 with 0/0xff shown 0], learned ids 1-60). Writes exact bytes only: `set_blitz_level` (level + slot count from level: 0 below 3, 1..5 at 3,7,12,20,30), `set_blitz_tech_learned` (page1/2 bits 1..30/31..60; forgetting clears equipped slots holding it, reported as 0-based `cleared_slots`), `set_blitz_equipped` (learned only, unique, within slot count; 0 clears). Refused during a blitzball game (`BLTZ_FLAG`) and other unsafe states via the shared `gate`, toasts same way as slices 1/2/4.
- Host API 47 (`ModManifest.CurrentApi = 47`; 43-46 lanes in flight): `ffxu.save.blitzball()`, `ffxu.data.blitz_player_name/blitz_team_name/blitz_tech_name` (reusing the game's own text resolvers, tech via existing `Text.Game.BlitzName(BlitzTechs)`; no copied name lists), `ffxu.cheats.save_set_blitz_level/save_set_blitz_tech_learned/save_set_blitz_equipped`. `IModBlitzTechNames.ResolveBlitzTechName` added. `MaxActions` raised 32 -> 40 (documented in `docs/modding.md`, which also gains the API 47 section and the Checks bullet).
- Bundled mod Lua: "Blitzball · Players & Techs" row (requires cheats) opening window `save-editor-blitzball`: team tabs (Aurochs first) + free agents, player cards with level step tabs (-10,-1,+1,+10,min,max) showing slots in use/available, learn view (60 tech cards tick-by-click) and equipped view (slot tabs s1-s5, equip cards, clear). mod.toml api=47, version 1.3.0.
- Live self-check `SaveEditorBlitzSelfTest` (`--selftest-save-editor-blitz --devsave=N --mods`), modelled on slices 1/2/4.

Tests (test-first; red steps real)
- Native red: `tools/native.sh test linux save_editor::blitz` -> 0 passed / 12 failed, then fixed; clippy clean; this session full suite `tools/native.sh test linux` -> 1060 passed / 0 failed / 2 skipped (log `.scratch/save-editor-5/native-test.log`); `build linux` + `install-unity linux` ok.
- EditMode red run 1: 587 total, 583 passed, 4 failed (`no short form` for "not during a blitzball game"; window team-tab assert read Tabs[0] instead of the tab with Id "0"; `learned_after` never copied to Lua callbacks; sections count 8 -> 9). Run 2: 586/587 (toast asserts wanted "Save Editor:" but the test mod's name is its id `editor47:`; reproduced alone 0/1, not a flake). Run 3: 587/587. Post-merge rerun on 3dccd7bf1: 587/587 passed, 0 failed (XML testcasecount=587, result=Passed). Filter: `SaveEditor|Modding|NativeExports|Cheat|ModActions|Blitz|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|CaptureFloat|AbilitiesUnlearn`; `check-test-filter.py` ok (8 classes incl. new `SaveEditorBlitzTests`, 5 tests). `tools/unity.sh check` -> FFXU compile ok.
- Player build: `tools/unity.sh build linux64` -> Succeeded (0 errors) at 3dccd7bf1; synced to x-boss.
- Live hidden x-boss run (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/save-editor-5`, `--selftest-save-editor-blitz --devsave=108 --mods --language=en --assume-focus --mute`, exit 0): PASS. Devsave 108, player 0 (Tidus) Lv 6 slots 1 learned [1,3,51]; level +10 -> 16 with slots 1 -> 3; tech 2 'Jecht Shot 2' learned and equipped in slot 2; in-game save + reload kept level 16, slots 3, learned [1,2,3,51], equipped [3,2,0,0,0]. Log: `.scratch/xleft/20261217-191313-3472220.log`, lines `ffx selftest save-editor-blitz: ... PASS (level +10 with its slots (1 -> 3), tech 2 learned and equipped in slot 2, save+reload kept all of it)`.
- Stills (not read; names for the lead): `.scratch/save-editor-5/shots/01-mods-cheats-off.png`, `02-mods-cheats-on.png`, `03-blitzball-window.png`, `04-level-raised.png`, `05-tech-learned.png`, `06-equipped.png`, `07-after-reload.png`. Run folders cleaned on x-boss and x-left.

Deliberately not done / follow-ups
- No team-size or roster edits (brief: only if the game's own signing routine were easy to call; it was not, so none). Read-only team sizes/rosters in the section read.
- `cleared_slots` in the learned answer are 0-based slot indices (native pushes 0..4); documented in modding.md API 47.
- `MaxActions` 32 -> 40 shipped with this lane (bundled editor needed it); reviewers may want it split out.
- Gear slice 3 (B499) files untouched; this lane adds a separate blitzball section for merge alongside it.
