# B546 save-in-cutscene: Anywhere saves work in an in-engine cutscene (the save loads at the room's entrance)

Owner-era request never landed: the 12-05 lane `cutscene-saveload` (branch `lane/cutscene-saveload`, worktree
/data/projects/ffx-unity-saveload, 7,388 commits behind) let a quick/Anywhere save be made during an in-engine
cutscene. Loading from a cutscene shipped since in B148 load-anywhere; saving there still says "Not during a cutscene".

## What is known

- Today: `Runtime/Saves/SaveRules.SaveReason` allows only code 1 (free control); native `saves.rs` sets the save
  availability codes.
- The old lane's approach (read it: `git -C /data/projects/ffx-unity-saveload show 99f74a7bf 556464295 1ac50d060`):
  treat a scripted event that owns the screen in a playable map as a cutscene (code 7), pack the live state, and the
  save loads at the room's entrance, not mid-scene. Menus, movies, battles, map jumps, fades, the title, its attract
  demo and Blitzball stay blocked. It had a `CutsceneSaveTest` self-test and native tests.
- B148 since built the load side, prompts and the loading cover: reuse its detection and wording, don't duplicate.

## Do

1. Port the idea onto today's code (do not merge the old branch). The save's details/prompt say it resumes at the
   room's entrance. Undo-a-load keeps its rules.
2. Tests that fail first (native rule tests + SaveRules), and a live self-test: save in a cutscene (developer saves 6,
   22, 71), load it, check room, story value and party, no title frame.

## Checks

- Native `cargo test` + clippy as RULES says; `tools/unity.sh check`; check-test-filter; EditMode with
  `SaveRules|SavesMenu|SaveAnywhere|LoadAnywhere|QuickSave|AllocationWindowsRuleTests|UiOrderTests`.
- Live on x-boss hidden, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/save-in-cutscene`, developer saves only.
