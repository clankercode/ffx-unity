# B268 macalania-cloister: the cloister skip offered at the wrong time, and not working on the way out

The owner, 2026-12-13 (build 152):

> when entering macalania cloister, the player goes through to fight seymour and then after that they do the
> cloister. But the skip menu comes up the first time it's entered, before seymore (even though at this point it's in
> it's completed state and only becomes undone when you leave). then, if i chose skip+destruction to start with,
> 'skip' ... skip doesn't work when i go back through

> my save 290 can be used to test the skip on the way out. it's after beating seymour

So in Macalania Temple the Cloister of Trials is walked through already solved on the way in to Seymour. The game
only resets it to unsolved as the party leaves after the fight, and the real trial is done on the way out. FFXU:
1. offers the skip on the first visit, when the cloister is in its solved state (wrong: nothing to skip);
2. if the owner picks "Skip it + Destruction Sphere" then, something is recorded or done early;
3. on the way out, when the trial really is unsolved, the skip doesn't work.

## Background

- The skip is B33 `cloister-skip` + B38 `cloister-all` + B139 `cloister-stuck`.
  - Native: `native/ffx-unity-core/src/cloister.rs` (`TRIALS`, `MACALANIA_STEPS`, `unfinished_trial()`: room 239,
    `story < done_story` 1550).
  - Unity: `Runtime/UI/Cloister/` (`CloisterView`, `CloisterRules`, the self-tests).
- Earlier evidence (read-only): `/data/projects/ffx-unity/.scratch/landed/cloister-all/` (`RESEARCH.md`, the steps,
  the Destruction Sphere chest work) and `.scratch/landed/cloister-skip/`, `.scratch/landed/cloister-stuck/`.
- The owner's report and save: `/data/projects/ffx-unity/.scratch/owner-2026-12-13d/` (`report.txt`,
  `save290-mcyt-after-seymour.bin`, read-only).

## Do

1. **Find the real "is this trial unsolved now" state** for Macalania. The story value alone says "unfinished" on
   the way in, but the room is solved then. Find what the game itself uses: the cloister's own flags or the room's
   script state, which the game resets when leaving after Seymour. Read the room's scripts (Atel; `docs/` and the
   ffx-rust/gd-ffx readers you already have) and compare the live state on the way in vs save 290 on the way out.
2. **Offer the skip only when the trial is really unsolved**, in every cloister: fix the class. Check whether any other
   cloister has a pre-solved pass or a state the story value misreads (Bevelle and Zanarkand especially), and use one
   rule for all.
3. **Make the skip work on the way out** (save 290): "Skip it" and "Skip it + Destruction Sphere" both finish the trial
   and leave the save as a real play-through would (the B38 rules: the chest, the sphere state, any counters).
4. **A choice made on the wrong visit:** whatever "Skip it + Destruction Sphere" recorded or did on the way in must not
   leave the save wrong, and must not stop the skip on the way out. If a per-visit record or a "done" status kept from
   the first visit blocks the second offer, fix that.
5. **Tests:** EditMode and native tests that fail without each fix: no offer on the pre-solved pass; the offer and a
   working skip on the unsolved pass; a first-visit choice not blocking the second.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test`; `tools/unity.sh check`; `tools/unity.sh test EditMode "Cloister"`.
- Live:
  - The way out: the owner's save 290 (they offered it for this test). Copy it only to the test box run folder,
    never into git; delete the copies from both boxes when done. Both choices, then check the chest, the item and the
    story value against `RESEARCH.md`.
  - The way in: a developer save or a room warp that reaches Macalania Temple before Seymour (devsave list in
    `docs/dev-tools.md`; if none reaches it, say so, and use a state-level test). No offer there.
  - Besaid on devsave 7/8 (or the save B33 used) still offers and skips as before.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/macalania-cloister tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/macalania-cloister/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- then the cause of each of the three faults, the fix, the rule used for all cloisters (with a table of the six),
  the tests (each failing without its fix), the live runs with pictures and log lines, and the sweep.

Commit it with `git add -f` last and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched") and
  `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/macalania-cloister`.
  - Developer saves, plus the one owner save named above (read-only source; copies only on the test boxes, deleted
    after). Never open `~/.config/unity3d/` or any other `.scratch/owner-*` save.
  - `--exclusive` at most 300 s, windowed. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data and saves:** nothing derived from the game and no save goes into git; keep them in
  `.scratch/macalania-cloister/`. `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- You may use one subagent (Sonnet or Opus) if useful.
