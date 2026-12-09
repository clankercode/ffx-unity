# B178 battle-fire: Remastered fire on battle models and weapons

Owner bug reports (2026-12-09, build 104, Mi'ihen Highroad battles, Remastered), read-only copies under
`/data/projects/ffx-unity/.scratch/owner-2026-12-09/reports/`:
- `2026-12-09_2002_mihn00_a` + `_2`: "tidus has a flame on his head for some reason" / "actually it wasn't tidus
  with a flame on his head, it was these other flames out here, maybe related to fire moomba".
- `2026-12-09_2010_mihn00_a`: "yeah lulu's moogle definitely has some of those remastered fire bit positioned wrong
  (see above lulu and to the left a bit)".
- `2026-12-09_2225_mihn00_a`: "auron's fire sword also looks bad with remastered fire and needs work (we should just
  handle weapon fire better in general)".
- Also seen in `2026-12-09_2233_mihn00_b`'s picture: a Remastered flame drawn in front of the Dual Horn's face.

The Remastered fire (B59 intro-fire, B122 fire-sizes, B131 fire-looks, B136 fire-screen, B161 fire-fixes; code under
`Runtime/Effects/` with `Fire` in the name, `docs/lanes/BACKLOG.md` fire entries) replaces the game's flame sprites.
In battle it seems to take flame positions that belong elsewhere (a moogle doll's sparks, a monster's breath or a
Fire-element effect) and to treat a weapon's fire (Auron's flame sword during an attack or Overdrive) like a torch.

## Do (fix the class, not each report)

1. Find which game effects in battle the fire detector takes as fire (dump the battle's effect list with its owners
   and bones: actor-attached sparks, Lulu's moogle, weapon effects, monster breath, spell effects) and where each
   Remastered flame is placed. Name the cause of each wrong flame.
2. Remastered fire in battle only replaces real, still flames (torches, braziers); effects attached to a moving actor
   or a weapon either follow their bone exactly every drawn frame (smooth, RULES "all 3D animation smooth") with a
   look made for a moving flame, or stay the game's own sprites. Choose per kind with a census, and say which.
3. Auron's flame sword (and any other weapon fire): a look that reads as a flame along the blade, following it in
   motion; or the game's own if a good one isn't possible: show both in pictures.
4. Pictures before/after for each report's case (devsave + `--battle=` for a Mi'ihen fight with Lulu and Auron;
   Auron's attack and his Overdrive; a Dual Horn), both looks; field torches unchanged (one picture).

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-fire`).
    Headless runs are already muted: don't pass `--mute`.
  - Developer saves only (`--devsave=N`; `--battle=...` and `--warp`/room tools reach most places). Never use an
    owner save and never open `~/.config/unity3d/`.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/`.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. Code must be
  IL2CPP-safe.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background and keep working.
- **Checks:** `tools/unity.sh check`; `tools/unity.sh test EditMode "<your filter>"` (test only what you touched,
  RULES); native lanes add `tools/native.sh clippy`, the native tests, build and `install-unity`;
  `tools/xleft.sh sweep 7 15 27`; cost (main-thread work, render thread, GPU: mean + p95) where you touch a hot path.
- Your EditMode filter: `Battle|Fire|IntroFire|TorchBob`.

## When done

Write `.scratch/battle-fire/REPORT.md`:
- line 1: `ready <sha>`;
- then per owner report: the cause, the fix (file:line) or why not, the before/after pictures' paths in `.scratch/`,
  the checks with numbers, the cost, and the owner-check text (what to try in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
