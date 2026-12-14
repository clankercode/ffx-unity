# Review and fix B347 movie-ask-stuck (agy Gemini 4 Neon, high)

You own the independent review of lane B347 in `/data/projects/ffx-unity-wt/movie-ask-stuck` (branch
`lane/movie-ask-stuck`). The implementer reported `ready 96c675138`; its report is `.scratch/movie-ask-stuck/REPORT.md`;
the brief is `docs/lanes/briefs/B347-movie-ask-stuck.md`. The diff is `git diff ffxu-dev...96c675138`
(`Runtime/Media/MovieView.cs`, `MovieCloseTest.cs`, `MovieNoPictureWatchTests.cs` and friends). This fixes the owner's
"missing movie" bug: after one movie closed mid-read, no later movie asked for its file.

## Do

1. Read `OneAsk` and every path in `MovieView.cs` that starts, parks, ends or drops a stock read or a replacement
   (`Close`, `AskStock`, `ImportStock`, `OnError`, the skip-refused path, game stop, window hidden). Prove no path can
   leave the gate shut for good, and that two reads of one file never run at once.
2. The watchdog: it must not fire while the gate is rightly waiting on an old long read (the implementer's last fix,
   made after its live check), must log at most once per movie, and must cost nothing per frame when idle.
3. The two nits the implementer left: a read that fails to start twice does not mark the movie failed; the
   self-test's failure text blames the read, not the gate. Fix them if small.
4. Re-run the live check, since the last fix came after it: devsave 22 with `--movie-reload-at` as in the report, on
   this branch (PASS: the reopened movie asks and shows its picture). Look at the pictures.
5. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Movie|NoPicture|OneAsk"`.
- Live on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/movie-ask-stuck-review`, developer saves only.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/movie-ask-stuck-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/movie-ask-stuck/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks, follow-ups and the owner-check line. Commit it last
(`git add -f` for REVIEW.md only) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git; clean the box after (`--host x-left clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
