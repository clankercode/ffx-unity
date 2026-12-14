# Review and fix B337 speaker-names-2 (agy Gemini 4 Neon, high)

You own the independent review of lane B337 `speaker-names-2`: the worktree
`/data/projects/ffx-unity-wt/speaker-names-2` (branch `lane/speaker-names-2`). The implementer reported
`ready 0403ea268`; its report is `.scratch/speaker-names-2/REPORT.md`; the brief is
`docs/lanes/briefs/B337-speaker-names-2.md`. The diff is `git diff ffxu-dev...0403ea268` (6 files, +309/-27): speaker
lines told apart by the game's own window kind (`TOSetMessageType`, kind 2/3 = speaker-name mode), read natively in
`message_text.rs` and used by `MessageView.cs` instead of the old window-0 / text-lookup rule.

## Do

1. **The rule as a class.** Check the report's claims against the code and the game: kind 2/3 means line 0 is the
   speaker, kind 0/1 never. Every place a speaker is drawn or split (field dialogue on any window, movie subtitles,
   battle dialogue `EVJIMAKU`/`CENTERMES`, Al Bhed windows `0x6002`/`0x7002`, multi-page messages, blitzball,
   route-map labels, tutorials, the empty-line-0 narration case) must follow the game's flag, not text or window
   number. List what changed for each and look for one that broke.
2. **Both owner reports:** `mtgz02` (window 1 dialogue) and `bvyt13` (the fayth's line). Check them live with
   developer saves or `--battle`/room warps where a developer save reaches them; pictures both looks, EN and JP.
3. **Native read:** the new field is read safely (bounds, stale window after close/reopen, a window reused with a new
   kind, read cost per frame); the C ABI stays compatible; 0 B/frame on the C# side.
4. Look at the pictures yourself (crops of the speaker line and the body text).
5. Fix what you find, each fix as its own commit with a test where one fits. Tests must fail before a fix.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux`, `tools/native.sh build linux`, `tools/native.sh install-unity
  linux`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "MessageView|MessagePages|GameUi|Shadow|Subtitle"`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/speaker-names-2-review tools/xleft.sh --host x-left sweep 7 15 27` exact.
- A progress build may hold the build lock: queue behind it.

## Finish

Write `.scratch/speaker-names-2/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks, cost, follow-ups and the owner-check line.

Commit it last (`git add -f` for REVIEW.md only) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait. If a turn
  ends on a server error, carry on from your notes.
- **Players:** only through `tools/xleft.sh` with `--host x-left` (or `--host x-boss`) and
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/speaker-names-2-review`; developer saves only; never
  `.scratch/owner-*` saves or `~/.config/unity3d/`; windowed; clean both boxes after (`--host x-left clean --all`,
  then `--host x-boss`).
- Nothing derived from the game goes into git.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
