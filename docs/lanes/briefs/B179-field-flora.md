# B179 field-flora: flora that fits the field, in cutscenes too, and never gone

Owner bug reports (2026-12-09, build 104, Mi'ihen Highroad South End `mihn00`, Remastered), read-only copies under
`/data/projects/ffx-unity/.scratch/owner-2026-12-09/reports/`:
- `2026-12-09_1952_mihn00`: "The generated flora in mihen highroad includes the ferns which don't really fit. here
  it should be more field-appropriate flora. tall grasses, small flowers, that kind of thing".
- `2026-12-09_1959_mihn00` (a cutscene): "no generated flora in cutscenes?"
- `2026-12-09_2009_mihn00` (field): "okay after a cutscene or something, no flora is generating at all under
  remastered now. unsure why."

The flora is R9 flora / R6 foliage / B100 kilika-flora / B126 indoor-tufts / B141 foliage-distance
(`Runtime/Look/` and `Runtime/Effects/` Foliage/Flora files; `tools/foliage-census.py`; BACKLOG has a "mihn00 patch"
follow-up from B100).

## Do (fix the class)

1. **Kinds by place:** flora picks its kinds from the room's biome. Open grass fields (Mi'ihen, the Calm Lands,
   Besaid's slopes, the Thunder Plains' edges...) get tall grasses and small flowers; ferns only in jungle and
   forest (Kilika, Macalania's edges). Derive the biome from the room's own data (textures, area, the census),
   not a hand list of one room; run the census over every outdoor room and list each room's biome and kinds.
2. **Cutscenes:** find why flora isn't drawn during a cutscene in a room that has it (game control / camera mode /
   a gate on the player state) and draw it there too, with the same density, unless the cutscene's camera makes it
   wrong (say which).
3. **Gone after a cutscene:** reproduce with a devsave that runs a Mi'ihen (or any flora room) cutscene and returns
   to the field; find the state that stops generation (a room reload, a camera cut, a cleared cache, a
   battle return) and fix it for every room. Add a test or a self-test that fails before and passes after.
4. Pictures: mihn00 before/after in the field and in a cutscene, one jungle room unchanged.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/field-flora`).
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
- Your EditMode filter: `Foliage|Flora|KilikaFlora`.

## When done

Write `.scratch/field-flora/REPORT.md`:
- line 1: `ready <sha>`;
- then per owner report: the cause, the fix (file:line) or why not, the before/after pictures' paths in `.scratch/`,
  the checks with numbers, the cost, and the owner-check text (what to try in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
