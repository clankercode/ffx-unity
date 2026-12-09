# B190 speed-fixes: Blitzball at your speed, no battle-intro music stutter above ×1

Owner bug reports (build 104/105, Remastered, ×2), read-only copies:
- `/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-10_0046_lchb08/`: "blitzball is one of the
  minigames where it changes to 1x, but we shouldn't do that
  for blitzball. the player probably wants it fast".
- `/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-09_2339_mihn00_a/`: "at higher game speeds (>1x)
  we can get a stutter in the battle intro music when
  loading into a battle."

Code: mini-game ×1 (`native/ffx-unity-core/src/minigame.rs`, `Runtime/UI/MinigameSpeed.cs`; B163, B170, B177), the
game's own speed booster and its excluded maps (`g_SpdCtrlExcludedMaps`, map 62 the pool), audio buses (B24: music
and ambience at 1×), the stretch (B18 WSOLA), battle loading (B95 load-hold, B106).

## Do

1. **Blitzball:** matches and the tutorial drills run at the player's chosen speed again (no ×1, no toast). Keep the
   reason in the code but off for blitzball; check that the game's own excluded-map rule doesn't force ×1 in the pool
   either, and if FFXU follows it, let blitzball follow the player's speed. The other mini-games keep ×1. Update the
   B170 owner check text in your report. Tests.
2. **Battle-intro music:** find why the music stutters when a battle loads above ×1 (a speed change mid-stream, the
   music bus switching rate, a load hitch starving the audio thread, the stretch restarting). Fix the cause for every
   music start at any speed; measure the gap before/after (the audio tests and self-tests can log buffer underruns or
   repeated/skipped blocks).

## Checks

- `tools/native.sh clippy`, native tests, build and `install-unity` if native changes; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Minigame|GameSpeed|Speed|Audio|Music"`.
- Live: a blitzball match at ×2 stays ×2; ten battle starts at ×2 and ×4 with 0 music gaps (state how measured).
- `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/speed-fixes`).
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

Write `.scratch/speed-fixes/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
