# B526 small-ui-fixes-6 — handoff (muse-wonder-1.0 → muse-ember)

Worktree: `/data/projects/ffx-unity-wt/small-ui-fixes-6`, branch `lane/small-ui-fixes-6`.
Brief: `docs/lanes/briefs/B526-small-ui-fixes-6.md`. Draft report: `.scratch/small-ui-fixes-6/REPORT.draft.md`.

## Done (committed)

- Code commit `d78930a7d` (14 files, after merge `18b5c656f` of `ffxu-dev`; branch was 33 behind, clean merge).
  Working tree is clean; Unity-resaved `Settings/*.asset`, `ProjectSettings/*.asset`, `Packages/` were restored.
- Item 1 (kami00 lightning window/minimap): passive minimap picture now follows new
  `MapView.ShowsMinimap` (field+player+setting, no control needed); `ModWindows` remembers each
  `under_minimap` window's last place — no top-left jump. Two new EditMode tests.
- Item 2 (Settings › Audio sliders): `WheelEvent` handlers removed from `PcMenuAudioRow`,
  `PcMenuScaleRow`, `PcMenuSubtitleScaleRow` (wheel scrolls the page, never changes a slider);
  knob restyled to menu chrome in `pc-menu.uss`. One new test.
- Item 3 (battle results): when stolen items AND gear drops (not the exchange), layout is 3 columns —
  Gil over Items, Stolen (280px), Equipment won (flex 1.4), nothing elided. Census test at 1600×900
  and 2738×1338 with long names (made-up names, not per-language tables — known follow-up).
- Item 4 (bika* autosave): own SDF cactuar sheet `AutosaveCactuarSprite` in the chocobo's sheet style;
  `OpeningView` feeds the level each tick; cactuar in `bika*`, chocobo elsewhere. Two new tests.
- Tests: red step in `.scratch/small-ui-fixes-6/red-test.log` (compile errors for the new seams; honest
  note: PcMenu/ResultsStolen reds are runtime fails, masked by those compile errors). Green:
  `unity-EditMode.UFBu63w8.xml` 614/614, 0 failed; `check2.log` ends `FFXU compile ok`.
  Earlier: green1 613/610/3, green2 613/613. A duplicate post-commit re-check (`bu6iyme6k`) was
  stopped at 00:0x to unblock the build queue — rely on UFBu63w8 + check2.log, do not re-run unless editing.
- Player build: DONE, succeeded 00:39 (`.scratch/small-ui-fixes-6/build1.log`:
  `FFXU build linux64: Succeeded (0 errors)`); `.build/player/linux64/FFXUnity.x86_64` exists.
  Do NOT sync stale: the binary matches HEAD `d78930a7d`.

## Still open (the only remaining work)

Live stills — both looks (Remastered + Classic via F7), 16:9 and owner's 2738×1338, per item — then
inspect each still yourself, write final `REPORT.md`, clean run folders on both boxes.

Rules for runs: players ONLY via `tools/xleft.sh` with
`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/small-ui-fixes-6`, `--mute`, `--headless --fresh --timeout 120`
on x-boss (or windowed on x-left); sync first; never run `FFXUnity.x86_64` directly; devsaves only —
never load owner saves; never open `~/.config/unity3d/`.

Concrete runs planned (from `docs/dev-tools.md` research):
1. Item 1: devsave 51 = kami00 (Thunder Plains South); bundled `lightning-dodges` mod is enabled=true
   by default — confirm the minimap stays and the bolt window sits under it.
2. Item 2: `--selftest-slider-control --devsave=7 --assume-focus --mute` saves `audio-WxH.png` +
   `interface-WxH.png` in `Paths.Data/selftest-shots`. "Before" reference is the owner screenshot
   (`/data/projects/ffx-unity/.scratch/owner-2026-12-17e/reports/2026-12-17_2252_nagi05/`); do not
   fabricate a pre-fix live still — say so in the report.
3. Item 3: `--selftest-battle-ui --devsave=82 --battle=6,0,0 --party=00060301020405ff --battle-ui-command=Steal`
   then flee (`--battle-ui-then-flee`, `flee-results.png`). A live steal+gear-drop in one battle is
   NOT guaranteed; the stacked layout is proven by the EditMode census at both sizes — report it that way.
4. Item 4: `--selftest-autosave-chocobo` verify mode with `--autosave-warp=137,0` (bika02) vs a
   non-desert room; sheet previews already verified: `.scratch/small-ui-fixes-6/cactuar-sheet.png`,
   `chocobo-sheet.png`.
5. Sizes: `--selftest-aspects --aspect-scene=settings` caps at 1920×1080; owner size 2738×1338 needs
   `--size 2738x1338` on the run and PNG dimensions must be checked before claiming them.

## Next step, exactly

1. `cd /data/projects/ffx-unity-wt/small-ui-fixes-6 && tools/xleft.sh --host x-boss sync`
   (then the still runs above with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/small-ui-fixes-6`).
2. Copy stills into `.scratch/small-ui-fixes-6/stills/`, open and check every one (text fits, nothing
   elided, window placed right). Update `REPORT.draft.md` → final `REPORT.md`
   (line 1 `ready d78930a7d`, still paths per item before/after, follow-ups: per-language census,
   honest before-still note for item 2, live steal+gear caveat for item 3).
3. Before the REPORT commit: re-check `git status`; restore Settings/ProjectSettings/Packages if dirty;
   `git add -f .scratch/small-ui-fixes-6/REPORT.md` then `python3 -I tools/check-privacy.py` then commit
   (subject `lane(small-ui-fixes-6): ...`, ≤72 chars, no attribution lines).
4. Clean run folders: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/small-ui-fixes-6 tools/xleft.sh --host x-left clean --all`
   and same with `--host x-boss`.
5. SendMessage lead "ffx-unity" the first line, then stop. Never run `tools/wt.sh land`; never push.
