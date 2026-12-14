# B336 x2-hair-see-through: FFX-2 hair draws through what is behind it

Owner bug reports 2026-12-14 18:49-18:51 (build 177, Bevelle `bvyt05` "The Inquisition", a cutscene, Remastered,
speed ×1.5, FFX-2 Yuna on):
- 18:49: "yuna (ffx-2 model), her hair is transparent but like makes stuff underneath it transparent too (which is
  wrong)".
- 18:51 (twice): "another view of transparent hair", "and another".
- The reports, without their saves, are in the main tree at `.scratch/owner-2026-12-14-f/reports/
  2026-12-14_1849_bvyt05/`, `_1851_bvyt05/` and `_1851_bvyt05_2/` (`report.md`, `snapshot.txt`,
  `player-log-tail.txt`). Read the text files only. Their cameras are listed there, so you can match the view.

## What we know

- FFX-2 models (`x2_*`) came in with lane B302 `x2-models` (`StateView3D.AttachX2Canonical`, `ClassicLibrary`,
  `ModelDetailSettings`, `native/ffx-import/src/chars.rs`); later lanes added cloth and low-HP poses (B302's
  follow-ups, `.scratch/landed/x2-models/`, `.scratch/landed/x2-low-hp/`).
- "Makes stuff underneath transparent" usually means a see-through material that still writes depth, or is drawn
  in the wrong order: whatever is behind it (the room, the body, other characters) never gets drawn there, so the
  clear colour or the far room shows through. Find the real cause; don't assume this one.

## Do

1. Reproduce from a developer save or a warp into `bvyt05` with FFX-2 Yuna on (and any other room where her hair
   overlaps scenery or another character), in both looks. Picture the fault (in `.scratch/`, never in git).
2. Find how the FFX-2 hair (and every other see-through part of every FFX-2 model: Rikku's and Yuna's hair,
   scarves, feathers, lenses, anything with alpha) gets its material: blend mode, depth write, render queue, cutout
   vs blend, and how FFX's own HD hair (lanes B185/B225/B245) does it. Fix it as a class: every FFX-2 part with
   alpha follows one rule, ideally the rule FFX hair already uses (alpha-tested core with depth, blended edges
   without depth, or whatever FFX hair does), so hair over a body, over another character and over the room all
   look right.
3. Census: list every FFX-2 model and submesh that has alpha, and its material settings before and after.
4. No per-frame allocations (`AllocCounter`); cost flat.

## Tests

- An EditMode rule test for the material rule (fails before, passes after).
- Live on x-left: FFX-2 Yuna in `bvyt05` from the owner's three camera views (or close to them) and one more room
  with hair over another character, both looks; pictures in `.scratch/`.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "ModelDetail|X2|Hair|Retarget|Cloth|LookSwitch"`.
- Native checks if you touch native code (`tools/native.sh clippy`, `test linux`, `build linux`, `install-unity`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/x2-hair-see-through tools/xleft.sh --host x-left sweep 7 15 27` stays
  exact.

## Report

Write `.scratch/x2-hair-see-through/REPORT.md`:
- line 1: `ready <sha>` or `blocked <sha>`;
- the cause, the rule, the census, tests (fail before, pass after), live pictures and sweep;
- an owner-check line ("try in build NNN: …").

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/x2-hair-see-through`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- The FFX-2 data file is read-only: never copy it; read it only through the import tools as B302 does.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and
    `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/x2-hair-see-through`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - Windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git.
- **Processes:**
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it.
- **Before each commit:**
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Commit each working step. If `ffxu-dev` moves, merge it (keep both sides).
