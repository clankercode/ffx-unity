# Review and fix B323 intro-skip-hint (agy Gemini 4 Neon)

You own the independent review of lane B323 `intro-skip-hint`, in the worktree
`/data/projects/ffx-unity-wt/intro-skip-hint` (branch `lane/intro-skip-hint`).
- The implementer reported `ready f24c5648b` (report commit d1a0720f0). Read:
  - its report `.scratch/intro-skip-hint/REPORT.md`;
  - its phase table `.scratch/intro-skip-hint/PHASES.md`;
  - the brief `docs/lanes/briefs/B323-intro-skip-hint.md`;
  - notes from another port that has this feature, `.scratch/intro-skip-hint/WASM-NOTES.md`.
- The diff is `git diff ffxu-dev...f24c5648b` (17 files, +1426/-16).

The owner said: "when we are in the intro sequence, eg starting up the game or after game over / soft reset, we
should have a nice skip hint if the user presses a button that isn't skip."

## Do

1. **Look at it.** Look at the implementer's four stills, then make your own on x-left from the head you review:
   keyboard and pad, both looks, 16:9 and 4:3, and a large Interface scale. Ask:
   - Is the hint polished, readable and in FFXU's style?
   - Is it clear of the subtitles and the Skip FMV button?
   - Is the timing (0.20 s fade-in, 4.0 s hold, 0.45 s fade-out) right for the owner's "nice"? The other port
     uses 0.5 s / 8 s / 0.5 s and restarts the hold when the opening starts.
   Fix anything that looks off.
2. **Input safety.** These are the riskiest changes, so read them closely:
   - The lane withholds non-skip presses from the game during intro phases. Can a withheld key get stuck held, or
     block a real skip, the title menu, the name entry or the first field control?
   - System hotkeys (Esc, F-keys, `~`) still work.
   - The new early skip of the start-up notice (`OpeningView.SkipNotice`): does it do exactly what the notice's own
     finish does?
   - The cold-boot auto-Start tap is now gated on `SkipIntro`. Check that `SkipIntro` On still skips the same way
     as before, and that `--skip-intro` and self-test automation are unchanged.
3. **The other port's pitfalls.** Check each against our code:
   - (a) A late skip after the phase has ended by itself must be dropped (title → New Game).
   - (e) Nothing changes while an FMV owns its own skip, apart from the hint.
   - (f) The skip press never reaches the title menu. Is there a test that pins it?
4. **Soft reset.** The report covers soft reset only by sharing the game-over path. Run a real soft reset once if
   our tooling has one, or say why it can't be done.
5. Fix what you find, each fix as its own commit, with a test where one fits.

## Checks

- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Opening|Movie|SkipFmv|CutsceneSkip|IntroSkip|Controls|Pause|UiOrder|SelfTestRetapGuard"`.
- Live on x-left (fresh `tools/unity.sh build linux64`, then `tools/xleft.sh --host x-left sync`):
  - `--selftest-intro-skip-hint` PASS, cold start and game over, both looks;
  - the Skip FMV self-test still PASS.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/intro-skip-hint-review tools/xleft.sh --host x-left sweep 7 15 27` stays
  exact.

## Finish

Write `.scratch/intro-skip-hint/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, what the pictures show, the checks, follow-ups, and the owner-check line.

Commit it last (`git add -f` for REVIEW.md only; never commit WASM-NOTES.md, pictures or logs) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and
    `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/intro-skip-hint-review`.
  - Developer saves only. `--exclusive` at most 300 s, windowed. Never touch this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. Other projects are read-only.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it (keep both
  sides).
- Processes:
  - Never `pgrep -f`, `pkill -f` or `killall`; wait on exact PIDs.
  - Never end your turn to wait; keep working while long jobs run.
