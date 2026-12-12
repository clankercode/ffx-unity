# B247 garment-pins: Yuna's dress tear and Kimahri's loincloth at the knees (B245 follow-up (d))

Two owner bug reports about cloth on HD party models in the Remastered look. Copies are read-only in the main tree's
`.scratch/owner-2026-12-12/reports/` (`report.md`, `screenshot.png`, `snapshot.txt`, `last-save`):
- `2026-12-10_2346_guad00` (party picker / Sphere Grid "Choose a member", build 126): "kimahri's dress/loin cloth is
  attached to his knees but shouldn't be". In the lead's look at the screenshot, Kimahri's green front cloth is
  stretched sideways between his legs at knee height, as if its bottom corners are skinned to the knees, while the
  game's garment hangs free from the waist.
- `2026-12-11_0017_kami01` (field, build 126): Yuna's dress has "a tear in the back". In the screenshot (Yuna seen
  from behind, top right) a dark slit runs down the back of her skirt.

B245 `hair-rebuild` (landed f105f6f9e) looked at both and found the pins agree with the body: Yuna's skirt 46/46 and
Kimahri's waist 40/40 pins match body positions and dominant joints (HD). It found no shared cause with the hair and
suggested: "investigate retarget/fallback and picker leg influences separately". So the cause is likely one of these:
- the non-pinned cloth vertices' skinning (bone weights to the thighs/knees, kept or lost when FFXU builds the
  cloth from the HD model, `ClothView.cs`, B208 `cloth-drape`, B194 `hd-sleeves`);
- the PS2-cloth-onto-c10x transfer (barycentric carry, B158 `hd-faces`; BACKLOG "Kimahri's eye rest repaired, PS2
  cloth carried onto c10x");
- a split seam in the skirt (two cloth pieces or a cloth piece and a skinned piece sharing an edge in the source but
  driven apart: the same class B245 fixed for hair, `HairSurface`);
- the picker's own pose path (`PartyPicker`, B150) and its leg influences.

## Goal

In the Remastered look, HD Yuna's skirt is closed at the back from every angle, standing and walking, and HD
Kimahri's loincloth hangs from his waist, free of his knees, in the picker, the field and the party menus. Battle
models (c002, c004) are checked the same way. Classic stays pixel for pixel.

## Do

1. **Find the cause, by measurement.** For each garment: which vertices bind to which bones, before and after FFXU's
   cloth build; which edges are shared in the source and split in FFXU's mesh (an open-edge count, as B245 did for
   hair); where the knee/thigh influence comes from. Write it in `.scratch/garment-pins/PLAN.md`.
2. **Fix the class**, not the two garments: every HD party model's cloth goes through the same rule. Census all party
   models (c101-c107, c001-c007): open shared edges in cloth before/after, and cloth vertices bound to leg bones below
   the hip that the game's mesh doesn't bind there.
3. **Pictures** (for the lead; you don't read them): close-ups of Yuna from behind (field, devsave 52 kami01) and
   Kimahri from the front in the picker and the field, before and after, with paths in the report. Use
   `--pose-closeup=MODEL`, `--pose-closeup-turn`, `--pose-clip` (`docs/dev-tools.md`).
4. **Tests (EditMode)** for the rule you keep (e.g. no shared source edge is split between drivers; no cloth vertex
   gains a leg-bone weight the source lacks), each failing with its rule broken.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Cloth|Hair|Pose|HdFaces|ModelDetail|PartyPicker"`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/garment-pins tools/xleft.sh sweep 7 15 27` stays exact.
- Cloth cost unchanged (main thread and job, kami01), 0 B GC a frame.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", the frame-time rule)
  and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first. Read the main tree's
  `.scratch/landed/hair-rebuild/REPORT.md` and `REVIEW.md`, and the BACKLOG cloth notes (search "cloth").
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/garment-pins`. Developer
  saves (`--devsave=52` shows the party in kami01). The owner's read-only quick saves above may be copied only into your
  run folder on the box; delete them from both boxes when done. Never use `~/.config/unity3d/`. `--exclusive` runs
  last at most 300 s and are windowed only. Never touch windows on this machine's desktop.
- **Images:** don't open or read images. Judge from numbers; list picture paths for the lead.
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/garment-pins/`.
  The game folder, `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/garment-pins/REPORT.md` (at most about 400 words, plus tables): line 1 `ready <sha>` (or
   `blocked <sha>`); the cause; each change (file:line); the census before/after; picture paths; the tests and how
   each fails when its rule is broken; the checks with numbers; an owner-check text.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), save
   copies included.
4. Stop, and reply with line 1 of REPORT.md.
