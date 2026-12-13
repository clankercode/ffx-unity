# Review and fix B299 blitz-setup-2 (medium effort)

You own the independent review of lane B299 `blitz-setup-2`: the worktree `/data/projects/ffx-unity-wt/blitz-setup-2`
(branch `lane/blitz-setup-2`). The implementer reported `ready d0d0a4c87`; its report is
`.scratch/blitz-setup-2/REPORT.md`; the brief is `docs/lanes/briefs/B299-blitz-setup-2.md`. The diff,
`git diff ffxu-dev...d0d0a4c87` (C# only, +271/-25):
- `MessageView.cs`: every piece of a game row list is now formatted in text order, so a blank line holding a lone
  colour code (`{0a:41}`) is no longer skipped (owner report 2221: rows stayed blue); pitched window lines are centred
  in their band instead of sitting (pitch−lineHeight)/2 high (2219/2221/2225);
- `Blitz/BlitzCards.cs`: the mark table card pinned bottom-right, inset 2.5% (2225);
- `BlitzTests.cs`.

## Do

1. **MessageView is shared by every game window** (dialogue, tutorials, menus, shops, battle help, Al Bhed text,
   subtitles), not only Blitzball. Check the text-order change and the band centring can't move or recolour text in
   other windows: colour codes that span lines, empty pages, `{0a:xx}` at the end of a page, choice rows, the B294
   ×2 message pages, B29 Al Bhed known letters. Run the wider filter below and look at one non-Blitz window live
   (dialogue or a shop) before/after at 100% and 70% Interface scale.
2. **Cost.** MessageView.Layout runs on every message: no new per-frame allocation, no extra work when nothing
   changes.
3. **Mark table** at 16:9, 4:3 and 21:9, both looks: clear of the lists and help text; nothing else on that page
   moved.
4. **Tests.** Each new test fails without its change: run one mutation yourself. Rerun the gates yourself.
5. Fix what you find, each as its own commit with a test.

## Checks

- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Blitz|MessageView|Message|Dialogue|Subtitle|AlBhed|Tutorial|Shop"`.
- Live from the head you review (`xleft.sh sync`): one Blitzball setup screen (positions or Set Mark) and one
  non-Blitz message window; pictures you look at yourself in `.scratch/blitz-setup-2/review/`, never in git.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-setup-2-review tools/xleft.sh sweep 7 15 27` stays exact.

## Finish

Write `.scratch/blitz-setup-2/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks, cost, follow-ups, and an owner-check text.

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-setup-2-review`.
  Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`. `--exclusive` at most 300 s,
  windowed. While ffx-multiplayer HOLDS, only one FFXU x-boss player runs at a time: prefer `--host x-left`. Never
  touch windows on this machine's desktop. Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it (keep both sides).
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait.
