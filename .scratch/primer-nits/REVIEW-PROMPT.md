# Review and fix B370 primer-nits (glm54)

You own the independent review of lane B370 in `/data/projects/ffx-unity-wt/primer-nits` (branch `lane/primer-nits`).
The implementer reported `ready 96167aa3f` (report commit 61378218b); read `.scratch/primer-nits/REPORT.md` and the
brief `docs/lanes/briefs/B370-primer-nits.md`. The diff is `git diff ffxu-dev...HEAD` (12 files: `ModHost.Api12/16/17/18`,
`PickupFeed`, `PrimerHelperSelfTest`, native `cheats.rs`, `docs/modding.md`, new `ModdingCheatToastTests`).

## Do

1. First merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **Refusal toasts.** Every refused cheat (AP, items, airship, primers; before queueing and on a game-thread no) goes
   through the one `CheatRefusalToast`/`RefuseCheat` helper; find any refusal path that still builds its own text.
   Toast = "mod name: short reason"; the log line and the answer to the mod keep the whole reason. Check the short
   forms map every reason the host can give (no reason falls through to a long or empty toast).
3. **Width.** The test measures toast width against the feed row (380 px). Check the seam measures the real font and
   style the feed uses, not a guess, and that a long mod name is handled (cut or ellipsis, never overflow).
4. **Counts.** The "scanned" ask must count the primers not known yet, the same number its button shows.
5. **Native list.** `cheats.rs` `NO_GAME_MAPS` + `no_game_map()` must give exactly the old behaviour for all five
   former copies (compare the old lists entry by entry); the pin test must fail if an entry is dropped.
6. **Tests fail first.** Confirm the two new tests fail on ffxu-dev's host code (revert 93da24bcb in a scratch branch
   or reason it through from the diff) and pass now.
7. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Modding|Cheat|Primer"`.
- No live run needed unless you change product code; if you do, one run via `tools/xleft.sh` with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/primer-nits-review`, developer saves only, then `xleft.sh clean --all`.

## Finish

Write `.scratch/primer-nits/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f` for
REVIEW.md only), then send the lead a short summary and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any owner save.
- Long jobs run in the background; wait on their exact PID and keep working. Don't end your turn while jobs run.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents. Don't read images.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
