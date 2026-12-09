# B177 minigames-1x-3: timed scenes without a clock run at ×1 too

The owner (2026-12-08, swin02): "during the jecht shot challenge (possibly other moments in the game too), if the
game speed is set to >1x, we should reset it to 1x for the duration of that minigame." B163 `small-fixes` built the
rule; B170 `minigames-1x` (landed d27668ca) added two reasons: 5, a game clock (a worker that sets window digits with
`MsgSetValue` then waits; 10 games), and 6, a blitzball match. Code: `native/ffx-unity-core/src/minigame.rs`,
`ffxu_minigame_state`, `Runtime/UI/MinigameSpeed.cs`, `Runtime/SelfTests/MinigameSelfTest.cs`.

B170's review (`/data/projects/ffx-unity/.scratch/landed/minigames-1x/REVIEW.md`) found four real-time scenes that
have no clock and no raw-pad loop, so nothing catches them yet:
- Mt. Gagazet Cave, the First Trial (`mtgz0700 w22`, Wakka's spinning-ring throw);
- Bevelle Cloister, the moving conveyor (`bvyt1100 w0`);
- Inside Sin, the Nucleus falling icicles (`sins0500`);
- Macalania Temple, the Guado escape (`maca0100`/`maca0200`).

Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first, then B170's
REPORT.md and REVIEW.md in `.scratch/landed/minigames-1x/` in the main tree, and its census under `census/`.

## Do (fix the class, not the four rooms)

1. **Find what these scenes share in the game's own data.** Read each worker's script (the census tools from B170
   decode them). Candidates: a worker that reads the pad every update (not raw-pad, maybe a button-edge read), a
   per-update timeout counter, a fail branch that resets the room, a player-control mode the game sets only here.
   Write down, per scene, the room, worker, the ops that make it timed, and when it starts and ends.
2. **Turn that into a marker** in `minigame.rs` (reason 7, or more than one if the scenes really differ), live like
   reason 5: true only while the worker runs its loop, false outside it, never while the worker is stopped, paused
   or suspended for a battle (B170's review fix `b34c493c` shows how).
3. **Run the new marker over every event and monster script** (the 378 + 361 B170 used) and list each match. Zero
   false positives in ordinary play: shops, save spheres, primers, cutscenes, menus, ordinary walking. If the marker
   catches other real timed scenes, list them; that is good.
4. **Keep everything B163 and B170 built:** the toast, the 2 s restore, Jecht Shot, Thunder Plains, the clocks,
   blitzball. Reasons keep their numbers; the ABI record version goes up if the record grows (header, Rust, C#).
5. **The self-test:** extend `--selftest-minigame` with at least one of these scenes if a developer save reaches it
   (`--minigame-warp` like B170); otherwise prove it with native unit tests on the real decoded scripts, as B170 did.

Out of scope: per-strike Thunder Plains (owner's call), other speed rules.

## Checks

- `tools/native.sh clippy`, the native tests, build and `install-unity`; `nm -D` shows the export.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "Minigame|GameSpeed|Speed"`.
- Live on x-boss: one scene if reachable (×2 → toast → ×1 → back to ×2 after it ends), and one ordinary room that
  must stay at ×2.
- `tools/xleft.sh sweep 7 15 27`.
- Cost: the per-update cost of the new scan in the field (B170's was ~26 µs median); fine under ~0.05 ms.

## Rules

- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with your own run folder
  (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/minigames-1x-3`). Headless runs are already muted: don't pass `--mute`.
  Developer saves only (`--devsave=N`). Never use an owner save and never open `~/.config/unity3d/`.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git (no decoded scripts, pictures or dumps); `.scratch/` only.
  Unit tests may use small hand-written byte sequences that mirror the ops.
- **The machine:** one Unity job at a time; check `free -g` first. Code must be IL2CPP-safe.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step.
- **Long jobs:** never sit waiting. Run them in the background and keep working.

## When done

Write `.scratch/minigames-1x-3/REPORT.md`:
- line 1: `ready <sha>`;
- then the shared trait per scene, the marker and where it lives (file:line), the census with every match, the live
  runs, the checks with numbers, the cost, and the owner-check text.

Commit it last with `git add -f`. Clean your run folders on both boxes, then stop.
