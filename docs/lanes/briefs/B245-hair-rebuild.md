# B245 hair-rebuild: rebuild the Remastered hair of Yuna and Rikku (and Kimahri), high-detail models first

The owner, 2026-12-12 (build 141): "hair still needs work". Yuna's and Rikku's hair must be fixed; Kimahri may need
work too. The high-detail (HD) models are the main target; the lower-detail models used in battle are to be checked.
**You are free to rebuild the Remastered hair however you like.** Earlier lanes (B185 `hair`, B198 `hair-roots`, B225
`hair-blend`, B227 `hair-sway-seam`, B230 `hair-leftovers`) kept the game's hair cards and tuned their sway weights.
That has not been enough, so don't start with another weight rule.

## What the owner sees (their bug reports)

Copies are read-only in the main tree's `.scratch/owner-2026-12-12/reports/` (`report.md`, `screenshot.png`,
`snapshot.txt`, and `quick-save/` where there is one). Also see `.scratch/owner-2026-12-10/reports/2026-12-10_1402_guad06/`.
- `2026-12-12_1813_kami01` (build 141, Free camera, HD Yuna from behind): "yuna hair at back, bad seams, holes in
  meshes, not simulated in the shape of hair, etc." The screenshot shows the back of her head as a few large flat cards.
  A dark gap runs across the crown, dark slits run between the cards, and the silhouette is faceted.
- `2026-12-11_0017_kami01`: "her hair is pretty self explanatory when she's moving, all kinds of bad meshing and weird
  gaps". Her dress has "a tear in the back".
- `2026-12-10_2325_ikai01`: "rikku has holes in the back of her head where her little braids connect".
- `2026-12-10_0346_genk16_a` (battle): "rikku's fringe bobs around a bit like it's not quite affixed properly. the base
  of the hair should be fixed to her scalp."
- `2026-12-10_2346_guad00` (party picker): "kimahri's dress/loin cloth is attached to his knees but shouldn't be".

## Goal

From every angle, standing still and moving, HD Yuna's, Rikku's and Kimahri's hair reads as one continuous mass of
hair:
- no gaps, slits or holes to the dark behind it;
- no flat faceted panels where the original's silhouette is round;
- roots fixed to the scalp;
- motion that keeps the shape of hair (it swings as locks, never splits apart).

The battle models (c002, c007, c004) are checked the same way and fixed where they show the same faults. Other
characters (Tidus, Wakka, Lulu, Auron) must not get worse; if your method fits them for free, say so, but don't spend
the lane on them.

## Freedom and limits

- **Any method.** For example:
  - weld and close the cards into a shell with an inner cap;
  - generate your own hair geometry over the scalp (strips or shells built from the cards' shape and texture);
  - drive the hair from a small set of guide chains (Burst jobs) that skin a continuous mesh;
  - a shader for the edges, or a mix of these.

  Replace `PartyHairMeshPrep`/`PartyHairRuntime` parts freely; keep what still serves.
- **Nothing of the game in git.** Geometry you build must be built at load from the game's data, or be your own
  procedural or authored assets that contain nothing derived from the game. No GPL/LGPL code.
- **Classic look is untouched** (Remastered only; Classic stays the game's own hair, pixel for pixel).
- **Cost:** each frame and model, report the hair's main-thread work, its job time and its GPU time in a busy room
  (kami01 or the Great Hall). Aim at about 0.3 ms main-thread for the whole party; a little over is fine if the look is
  right. 0 B GC a frame. Prepare work goes at load, off the main thread where you can.
- **Smooth:** blended every frame, never 30 Hz steps; game speeds ×1-×4; cuts and teleports snap, never swing.
- IL2CPP-safe code (RULES).

## Start from

`tools/wt.sh new hair-rebuild`. Read:
- `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", the frame-time rule);
- `Runtime/Look/Hair/`: `PartyHairMeshPrep.cs`, `PartyHairRuntime.cs`, `PartyHairProfile.cs`, `PartyHairSelfTest.cs`;
- the BACKLOG hair notes (search "hair"), and `.scratch/landed/hair*/REPORT.md` (what was tried and why it failed);
- `docs/dev-tools.md` on `--selftest-pose`, `--pose-closeup=MODEL`, `--pose-closeup-turn`, `--pose-closeup-lift`,
  `--pose-clip`, `--pose-shots`, `--battle=F,G,N`, `--party=HEX` (close-ups, clips and battle poses).

## Do

1. **Pictures first (before).** Capture close-ups of HD Yuna (c102), HD Rikku (c107) and HD Kimahri (c104) from behind
   and above, from the side, and from the front, standing still. Add a 60 fps clip of each walking and turning. Do the
   same for the battle models in a battle. List them in `.scratch/hair-rebuild/PICTURES.md` with what each shows.
2. **Pick the method.** Write a short plan in `.scratch/hair-rebuild/PLAN.md`: what you rebuild, why it removes the gaps
   and facets for the class (every card-hair model, not one view), and what it costs. Then build it.
3. **After pictures.** The same views, clips and battle shots with your hair, side by side with the before ones. Add a
   contact sheet per character (`sheets/`).
4. **Measured checks**, so the pictures are not the only proof:
   - a hole/gap count: dark pixels behind the hair in the close-ups that rest-pose sway-off does not have, before and
     after, still and in the clip;
   - root drift: scalp-anchored vertices' distance from the head bone over the clip (should be about 0).
5. **Tests.** EditMode tests for the rules your method keeps: no open edges facing the camera side of the shell, or
   whatever your method's invariant is; roots fixed; Classic untouched. Each test must fail with its rule broken.
6. Kimahri's loincloth (guad00 report) and Yuna's dress tear are cloth, not hair. Note what you find. Fix them only if
   the cause is the same as the hair's; otherwise write them up for a follow-up lane.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Hair|Pose|Cloth|HdFaces|ModelDetail"`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hair-rebuild tools/xleft.sh sweep 7 15 27` stays exact (Classic and 2D
  untouched).
- The cost run above (mean / p95 / p99, hair on vs off).

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:**
  - Run players only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hair-rebuild`.
  - Saves: use developer saves where they show the character (`--devsave=N`; see `docs/dev-tools.md`). Where none
    does, use the owner's read-only quick saves from the report folders above, copied only into your run folder on the
    box, and delete them from both boxes when you are done. Never use `~/.config/unity3d/`.
  - `--exclusive` runs last at most 300 s and are windowed only.
  - Never touch windows on this machine's desktop.
- **Images:** you may open and read your own pictures and the owner's screenshots. Judge from them and from numbers.
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:**
  - Nothing derived from the game goes into git: pictures, clips and logs stay in `.scratch/hair-rebuild/` (git-ignored).
  - The game folder, `upstream/` and ffx-rust are read-only.
- **The machine:** run one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:**
  1. Restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`.
  2. `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.

  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/hair-rebuild/REPORT.md` (at most about 500 words, plus tables):
   - line 1: `ready <sha>` (or `blocked <sha>`);
   - the method and why it fixes the class;
   - each change (file:line);
   - the before/after pictures (paths), the gap counts and root drift;
   - the cost table;
   - the tests and how each fails when its rule is broken;
   - the checks, with numbers;
   - an owner-check text (what to look at, where, which save).
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), the save
   copies included.
4. Stop, and reply with line 1 of REPORT.md.
