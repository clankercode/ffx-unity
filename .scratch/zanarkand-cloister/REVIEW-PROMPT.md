# Review and fix B321 zanarkand-cloister (glm-5.4)

You own the independent review of lane B321 `zanarkand-cloister`, in the worktree
`/data/projects/ffx-unity-wt/zanarkand-cloister` (branch `lane/zanarkand-cloister`).
- The implementer (agy Gemini) reported `ready b66eafc9c`. Its report is `.scratch/zanarkand-cloister/REPORT.md`,
  its research is `.scratch/zanarkand-cloister/RESEARCH.md`, and the brief is
  `docs/lanes/briefs/B321-zanarkand-cloister.md`.
- The diff is `git diff ffxu-dev...b66eafc9c` (8 files, +281/-27).
- In `native/ffx-unity-core/src/cloister.rs`, Zanarkand's step 2 changed from `w33 e2` to `w42 e4`, and its stall
  tail changed from story 2785 / map 318 to story 2775 / map 317. The skip now stops before the Spectral Keeper
  instead of skipping it.
- `CloisterSelfTest` gained `--cloister-expect-room`, `--cloister-max-story` and `--cloister-expect-battle`.

The owner said: "when skipping the zanarkand cloister, it should not skip the boss. rather it should skip to the
boss."

You must not read image files. Judge from logs and code.

## Do

1. **The sequence.** Check the claimed real sequence against the scripts yourself, read-only, with the same
   disassembly tools the report names:
   - `dome0700 w39 e46` sets 2775;
   - `w42 e4` maps to 317 when story is 2775;
   - `dome0200 w11 e2` starts battle 517 (Spectral Keeper);
   - the win writes 2780 and jumps back to 320;
   - `w33 e2` writes 2785 and goes to 318.
   Is 2775 at map 317 entrance 0 exactly what a real solve leaves? Is there any write a real walk through `w42 e4`
   makes that the tail skips (e.g. a fade, a flag, party or camera state, the save sphere `w9`)? Does the
   non-stall path (steps run in order) and the stall path (tail) end in the same state?
2. **No regressions.** Check that:
   - the other five cloisters' rows are unchanged;
   - the prize ("Skip it + Destruction Sphere", Magistral Rod) is still taken exactly once;
   - "Play it myself" changes nothing;
   - a revisit at story ≥ 2775 doesn't offer the skip.
3. **The self-test flags.** Do they only add checks (no change to what PASS meant before), refuse nonsense values,
   and fail when the battle does not start within the limit?
4. Fix what you find, each fix as its own commit, with a test where one fits.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux`, `tools/native.sh build linux`,
  `tools/native.sh install-unity`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "Cloister|DebugLauncher|StatusPage|TestHelper"`.
- Live, from the head you review (fresh `tools/unity.sh build linux64`, then `tools/xleft.sh --host x-left sync`).
  Use the report's command lines for these three, all on developer save 98:
  - the Zanarkand skip;
  - the Zanarkand prize;
  - one other cloister's skip.
  Each must PASS, and the log must show the battle at room 317.

## Finish

Write `.scratch/zanarkand-cloister/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, the sequence answer, checks and follow-ups.

Commit it last (`git add -f` for REVIEW.md only; no pictures or logs in git). Then send the lead (team-lead) its
first two lines plus a three-line summary, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and
    `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/zanarkand-cloister-review`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`. Windowed.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it (keep both
  sides).
- Processes:
  - Never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started; wait on exact PIDs.
  - Never end your turn to wait; keep working while long jobs run.
