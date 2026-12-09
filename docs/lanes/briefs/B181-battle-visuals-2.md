# B181 battle-visuals-2: outlines underwater, pyrefly counts, the Scan window, aeon KO

Owner bug reports (2026-12-09, build 104, Remastered), read-only copies under
`/data/projects/ffx-unity/.scratch/owner-2026-12-09/reports/`:
- `2026-12-09_1920_lchb08` (the Luca stadium pool battle, underwater): "outline doesn't match model underwater."
- `2026-12-09_1922_lchb08` (same): "we have too many of our new pyreflies for these small enemies, notice how there
  are fewer normal pyreflies compared to ours."
- `2026-12-09_2233_mihn00_b` (Mi'ihen, a Dual Horn): "the health bar from Encounter counter plugin is drawn over the
  scan result." (The picture shows the monster's small HP bar drawn over the Scan window.)
- `2026-12-09_2239_mihn00_a` (Mi'ihen, an aeon): "aeon going down, body disappears immediately".

Code: target outlines (B85 battle-menu-ux, B87 portrait-outline, B165 shadows-outlines), the underwater look (R8,
B93), PyreSmoke and its count (R1b, B79, B109 pyrefly-count), the battle HUD and Scan window (B84 battle-hud,
B48 sensor, B160 battle-fixes), the death fade (B109 `ActorFader`).

## Do (fix each class)

1. **Outlines underwater:** the outline must follow the drawn mesh where the underwater pass distorts or moves it
   (the same vertex/screen offsets); outlines elsewhere unchanged.
2. **Pyrefly count:** scale our pyreflies to the game's own count for that death (read it, or match the game's
   per-size rule) so small fiends release few; B109's boss counts stay.
3. **HUD order:** every FFXU battle overlay (monster HP bars and labels, the encounter counter's bars from
   B84/B160) draws under the Scan window and other game windows that should cover it; fix the class (one order for
   all overlays), not one bar.
4. **Aeon KO:** when an aeon is defeated, its body fades as the game does (find what the game shows: a dissolve,
   pyreflies), not gone in one frame; check the cause (ActorFader, the death detection, the stand-in hide).
5. Pictures before/after for each; a devsave + `--battle=` for the pool fight, a Mi'ihen fight, an aeon KO.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-visuals-2`).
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
- Your EditMode filter: `Battle|Outline|Underwater|PyreSmoke|Sensor|BattleHud`.

## When done

Write `.scratch/battle-visuals-2/REPORT.md`:
- line 1: `ready <sha>`;
- then per owner report: the cause, the fix (file:line) or why not, the before/after pictures' paths in `.scratch/`,
  the checks with numbers, the cost, and the owner-check text (what to try in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
