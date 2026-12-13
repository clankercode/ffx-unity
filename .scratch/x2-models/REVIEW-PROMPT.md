# Review and fix B302 x2-models (high effort)

You own the independent review of lane B302 `x2-models`: the worktree `/data/projects/ffx-unity-wt/x2-models`
(branch `lane/x2-models`). The implementer (agy, Gemini 4 Neon) reported `ready d90ffc1e2`; its report is
`.scratch/x2-models/REPORT.md` (feasibility in `.scratch/x2-models/FEASIBILITY.md`); the brief is
`docs/lanes/briefs/B302-x2-models.md` (owner request: optional FFX-2 models for Yuna and Rikku in FFX). The diff,
`git diff ffxu-dev...HEAD` (19 files, +1490/-64): native `ffx-import` (`chars.rs`, `lib.rs`, `rig.rs`: a lazy
read-only `FFX2_Data.vbf` opener and `x2_*` model paths), `ffx-unity-core` (`classic.rs`, a new export
`ffxu_classic_has_x2_archive`), C# `ModelDetailSettings.cs` (model swap), `ClothChains.cs` (gravity drape + body
capsules), `ProceduralBlink.cs`, `StateView3D.cs`, `PartyPickerStage.cs`, `ReserveIdle.cs`, `OptionsPanel.cs`,
`UserSettings.cs` (`YunaModel`/`RikkuModel`), a self-test and tests.

## Do

1. **The archive.** `FFX2_Data.vbf` is the owner's game file: it must only ever be opened read-only, never copied,
   cached to disk beside the game, or written. Check every open path and the `FFXU_DISABLE_X2_ARCHIVE` /
   `--no-x2-data` guards. With the setting off (default) nothing may open it or cost anything per frame.
2. **The swap.** Where FFXU picks `c002`/`c007` (and `c102`/`c107`) it swaps to the FFX-2 model only for the
   default outfits; every story outfit falls back. Check F7, a live Settings switch, room changes, battle start/end,
   the Party Picker, reserve portraits, the CTB portraits, cutscenes, save/load: no stale model, no leak, no NRE when
   the archive is missing, the right model on return to FFX.
3. **Cloth change is shared code.** `ClothChains.cs` gained a gravity drape and body capsules: check it can't change
   any FFX character's cloth when the X-2 option is off (Auron's coat, Lulu's dress, Kimahri, tassels; B208, B194).
   Run a before/after picture of one FFX character with cloth to prove it.
4. **Cost.** The lane measured battle main thread +0.91 ms mean / +1.56 ms p95 with both swaps on (field +0.51). Find
   where it goes (per-frame retarget, capsule collision, drape) and cut what's easy; cost budgets are guides, but a
   per-frame allocation or a repeated lookup should go. Off must cost 0.
5. **Weapons.** Yuna keeps her staff, Rikku's FFX claw is hidden (her targe stays): confirm the hide can't leak onto
   FFX Rikku after switching back, and that it's keyed on the model, not on a name.
6. **Tests.** Each new test fails without its change: run one mutation yourself. Rerun the gates yourself.
7. Fix what you find, each as its own commit with a test.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test`; `tools/native.sh install-unity`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "ModelDetail|NativeExports|Cloth|PartyPicker|ReserveIdle|Portrait|OptionsPanel"`.
- Live from the head you review (`xleft.sh sync`), on x-boss (the box with the FFX-2 archive): one field room and one
  battle with both swaps on, both looks; one FFX character with cloth with the option off, before/after. Pictures you
  look at yourself; they stay in `.scratch/x2-models/review/`, never in git.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/x2-models-review tools/xleft.sh sweep 7 15 27` stays exact.

## Finish

Write `.scratch/x2-models/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks, cost before/after, follow-ups, and an owner-check text.

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/x2-models-review`.
  Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`. `--exclusive` at most 300 s,
  windowed. Never touch windows on this machine's desktop. Clean both boxes after (`--host x-left clean --all`, then
  `--host x-boss`).
- Nothing derived from the game goes into git (no game art, models, text or pictures). The game folder (including
  `FFX2_Data.vbf`, never copied), `upstream/`, ffx-rust and Steam are read-only. No GPL/LGPL.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it (keep both sides).
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait.
