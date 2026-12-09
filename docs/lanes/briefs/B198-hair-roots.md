# B198 hair-roots: hair roots stay fixed to the scalp (Rikku's fringe bobs in battle)

Owner bug report (2026-12-10 03:46, build 109, Remastered, battle on the Moonflow north bank `genk16_a`), read-only
copy: `/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-10_0346_genk16_a/`:
"in battle, rikku's fringe bobs around a bit like it's not quite affixed properly. the base of the hair should be
fixed to her scalp."

Code: B185 hair (landed 1cfbf5bb, owner check 181): `Runtime/Look/Hair/PartyHairRuntime.cs`, `PartyHairProfile.cs`,
`PartyHairMeshPrep.cs`, `PartyHairSelfTest.cs`. Read B185's BACKLOG entry and its REVIEW (in
`.scratch/landed/hair/`) first.

## Do

1. **Measure the class:** for every party member with moving hair (Tidus, Yuna, Wakka, Lulu, Kimahri, Auron,
   Rikku), in battle and in the field, both looks, at ×1/×2/×4: how far each hair strand's root vertices move from
   their skinned (head-bone) position. Before numbers per character.
2. **Fix it for all:** roots pinned to the skinned head (zero offset at the root), motion fading in along the strand
   (the weight curve per profile), no stretch or gap at the scalp line. Rikku's fringe is the owner's case; fix the
   shared cause, not a Rikku-only tweak.
3. Hair still moves (owner check 181: Yuna's hair trails, Wakka's pompadour steady at ×4); F7 Classic stops the
   motion as before.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Hair|ModelDetail|Cloth|HdFaces|Anim"`.
- After numbers (root offset ≈ 0 for every character) and close-up pictures/60 fps clips of Rikku's fringe in
  battle before and after (a developer save with Rikku in the party, `--battle=`).
- Cost: main-thread work, render thread, GPU (mean + p95) in a three-member battle.
- `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hair-roots`).
    Headless runs are already muted: don't pass `--mute`. `--exclusive` runs at most 300 s.
  - Developer saves only (`--devsave=N`; `--battle=...` and `--warp`/room tools reach most places). Never use an
    owner save and never open `~/.config/unity3d/`. Never touch windows on this machine's desktop.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/`. The game folder,
  `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. Code must be
  IL2CPP-safe. `tools/unity.sh` takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background and keep working.

## When done

Write `.scratch/hair-roots/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
