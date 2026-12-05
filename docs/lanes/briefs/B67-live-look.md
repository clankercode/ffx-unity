# Lane B67 `live-look`: switch between Classic and Remastered while playing

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An Opus lane (high).

## Why

The owner, 2026-12-04 (BACKLOG, Remaster look, "Switch between the original and new graphics while playing"): "some
remakes have a toggle where you can switch between old and new graphics. That would be cool for us to do, too, and it
would allow you to preserve a vanilla look for comparison to the baselines". Design section 7: "Two paths, switchable
at run time (F7, as gd-ffx)". Read the BACKLOG entry whole: one key, live, in the menu; no pause, hitch or reload;
Classic is one whole-game state that every remaster feature reads; a side-by-side or wipe view in the dev menu.

## What is there today

- `GameSettings.ForceClassic` (`Runtime/GameSettings.cs` line 23) is a start-up constant from `--look=classic`. Every
  remaster feature reads it, in these files (not tests): `Battle/Ragdolls/RagdollDirector.cs`,
  `Effects/Remaster/RemasterRuntime.cs`, `Look/AntiAliasing/AntiAliasingPass.cs` and `AntiAliasingRuntime.cs`,
  `Look/Fire/FireLook.cs`, `Look/Foliage/FoliageRuntime.cs`, `Look/GroundShadows/GroundShadowView.cs`,
  `Look/ScreenPasses/ScreenPassesRuntime.cs`, `Look/Shadows/ShadowSettings.cs`, `Look/Underwater/UnderwaterRuntime.cs`,
  `UI/BattleMenuView.cs`, `UI/Battle/Overdrive/OverdriveScreens.cs`, `UI/OptionsPanel.cs`, `UI/PickupToasts.cs`,
  `UI/SkipFmvButton.cs`, `UI/Ui.cs`. Flora (`Look/Flora/`) swaps map materials (`FFXU/Flora/MossMap`, seabed plants),
  foliage swaps to `FFXU/Foliage/Map`, shadows change URP pipeline fields, AA and upscaling add passes. Some of these
  read the flag once (at room build, at start-up, in a static `Forced` field) and would not notice a change.
- Settings rows already hide or grey in Classic ("Off (Classic look)").
- `F7` is reserved and withheld from the game (`FfxuKeys.cs` near line 103-109) for exactly this.
- The sweep (`tools/xleft.sh sweep`) runs with `--look=classic` and must stay exact.

## What to build

1. **One live look state.** `Look.Classic` (or a similar name: a static with a change event, and the frame it last
   changed), set at start-up from `--look=classic` and from a saved setting, changed by F7 and by a Settings ›
   Graphics row "Look: Remastered / Classic". `--look=classic` pins it (the row says "(command line)" and F7 does
   nothing, so the sweep can't be switched by accident). Replace every `GameSettings.ForceClassic` read with it, and
   make each feature react to a change on the next frame: materials swapped back and forth (flora, moss, foliage,
   seabed, fire cards given back, ground shadows), pipeline fields restored (shadows, AA, upscale; the shadows lane's
   "Off restores 8 pipeline fields" logic is the model), effect replacements (pyreflies, footprints, fire, ragdolls)
   handed back to the game's own. Anything that truly can't switch live (say so, with the reason) switches at the next
   room load, and the row says so.
2. **No hitch.** Both paths stay resident; the frame after the press is already the other look. Measure the switch
   frame on x-left (`--exclusive`, main-thread work minus waits, render thread, GPU) in three rooms: Besaid beach
   (save 7), Kilika woods (save 15) and the opening campfire. The brief's goal: no frame over 16 ms at the press.
   A short cross-fade (0.2 s) is optional; only if it costs little.
3. **The proof.** A self-test `--selftest-live-look`: from Remastered, press F7, wait two frames, take a picture; the
   picture must match a run started with `--look=classic` at the same update within the sweep's own noise
   (`tools/xleft.sh sweep`'s comparison; report the mean RGB difference). Then F7 back and check the Remastered
   picture matches a plain Remastered run the same way. Saves 7, 15 and 27 at least.
4. **A wipe view (dev builds).** In the debug launcher (`~`, `LauncherEntries.Add`): "Look wipe": the screen split at
   a draggable vertical line, Classic on the left, Remastered on the right, live. Simplest form that works: render the
   frame twice is too costly; render the Classic look into a second camera's target only while the wipe is open, and
   say its cost. If a live split is too much for this lane, ship the F7 switch and write up the wipe's design for later.

## Checks

- EditMode tests: the state (command-line pin, saved setting, change event), each feature's switch (materials and
  pipeline fields restored exactly; a test per feature where it can be tested without a GPU).
- `--selftest-live-look` on x-left (and hidden x-boss), the three pictures' differences in the report.
- The sweep `tools/xleft.sh sweep 7 15 27` exact (nothing changes with `--look=classic`).
- The switch-frame costs (main-thread work minus waits, render thread, GPU, the GPU-others line).
- `tools/unity.sh check`, `tools/unity.sh test` (0 failed), `python3 -I tools/check-privacy.py`.

## Files you own

- New: `Runtime/Look/LiveLook/` (the state, the switch, the self-test, the wipe), its tests.
- Every file above that reads `ForceClassic`: the read becomes the live state, plus what each feature needs to undo
  and redo itself. Keep each change small and in the feature's own style.
- `UI/OptionsPanel.cs`: the Look row. `FfxuKeys.cs`: F7's binding (it stays withheld from the game).
- `docs/dev-tools.md` and `Runtime/Look/README.md`: the switch and the wipe.

Other lanes now: room-warp (B66; native map jump, `Runtime/Debug/RoomGraph/`), battle-cameras (B52;
`BattleHudView.cs`, a battle camera seam), lua-mods (B62; `Runtime/Modding/`, a Mods page in `OptionsPanel.cs`),
falling-water (R10; `Runtime/Look/FallingWater/`: it will read the live state when it lands; tell the lead its hook),
background-power (B61, under review; a Display row in `OptionsPanel.cs`). Expect small merge conflicts in
`OptionsPanel.cs`; merge `ffxu-dev` often.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES). Developer saves only.

## When done

Write `.scratch/live-look/REPORT.md` in the worktree: what switches live and what waits for a room load (with why),
the proof's differences per save, the switch-frame costs, the wipe (built or designed), the checks with their numbers,
and what is still risky. Commit on `lane/live-look`.
