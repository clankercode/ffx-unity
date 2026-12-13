# Review and fix B306 cloister-followups (medium effort)

You own the independent review of lane B306 `cloister-followups`: the worktree
`/data/projects/ffx-unity-wt/cloister-followups` (branch `lane/cloister-followups`). The implementer (glm-5.4)
reported `ready b41e50bce`; its report is `.scratch/cloister-followups/REPORT.md`; the brief is
`docs/lanes/briefs/B306-cloister-followups.md`. The diff, `git diff ffxu-dev...b41e50bce` (C# only, +261/-16):
- `StatusPage.cs` / `ArenaPage.cs`: hidden ScrollViews no longer take keyboard focus (the cloister self-test found 8
  hidden focusable controls in 163/164); `FieldMenuPagesTests.NoFieldMenuPageKeepsAControlThatCanTakeFocus` checks
  every `IFieldMenuPage`;
- `CloisterSelfTest.cs` / `CloisterManualSelfTest.cs`: install only when `BuildFlavor.IsDev`; the settle loop waits
  on control with 90 s / 60 s deadlines.

## Do

1. **Focus.** A field-menu page that hides its focusable controls must not break keyboard and pad navigation on that
   page when it is shown: the Status page's right column and the Arena list still scroll and take input. Look at one
   live (keyboard and pad) on x-left before and after.
2. **The page test** really covers every page, including ones added later (reflection or a registry, not a hand
   list), and fails without the fix: run one mutation yourself.
3. **IsDev gate.** Release players must still run the self-tests that `tools/release.sh` uses (check its player
   checks and flags: a self-test it runs must not be dev-only). Production players must not get the cloister
   self-tests.
4. **Settle loop.** The new deadlines can't make the test pass early or hide a real stall. The report says the
   manual test ends seconds before its 180 s deadline: judge whether the deadline needs room and fix it if so.
5. Fix what you find, each as its own commit with a test where one fits.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "StatusPage|Cloister|FieldMenu|Arena"`.
- Live from the head you review (fresh player build, `xleft.sh sync`):
  `--selftest-cloister-manual --devsave=7 --assume-focus --mute` on x-left PASS; the Status page and the Arena page
  opened and moved through with keys.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloister-followups-review tools/xleft.sh sweep 7 15 27` stays exact.

## Finish

Write `.scratch/cloister-followups/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks, follow-ups, and an owner-check text.

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloister-followups-review`.
  Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`. `--exclusive` at most 300 s,
  windowed. Prefer `--host x-left`. Never touch windows on this machine's desktop. Clean both boxes after
  (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it (keep both sides).
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait.
