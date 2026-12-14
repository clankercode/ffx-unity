# Review and fix B360 results-gear (agy Gemini 4 Neon, high)

You own the independent review of lane B360 in `/data/projects/ffx-unity-wt/results-gear` (branch `lane/results-gear`).
The implementer (glm-5.4) reported `ready 0c376fb84`; its report is `.scratch/results-gear/REPORT.md`; the brief is
`docs/lanes/briefs/B360-results-gear.md` (owner: gear drops on the battle results page show the slot dots and an
approximate gil value, `10k` / `123k` above 10,000). The diff is `git diff ffxu-dev...HEAD` (18 files, ~1.5k lines:
native `shop.rs` / `spoil_gear.rs` price reads, `BattleEndView` rows, `WonGearCard`, a results-gear self-test, tests).

## Do

1. First merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **The blocker to close:** the lane reads the price from the game's shop price table, which the game loads only while
   a weapon shop runs, so in normal play every row shows dots and "price unknown". That does not meet the brief. Find
   the sell value without a shop: how the game computes an equipment piece's sell price (from its abilities' and base
   values, read-only from the game's data files or tables the game keeps loaded; references `upstream/ffx-rust`, ff33
   notes, `/data/projects/ffx-*`, read-only), check it against the shop's Sell list on a developer save for several
   pieces (0-4 abilities, weapon and armour), and make the rows show it in a live battle. Say in REVIEW.md where the
   number comes from and how you confirmed it. If it truly can't be had without a shop, say why and what you tried.
3. Native safety (release 185's EditMode run shows memory corruption since build 184, lane B363): the new native code
   only reads game memory, bounds-checks every read, and refuses cleanly when no game or no battle is loaded.
4. Rows: the dots reuse the field menu's model and look; the abbreviation rule and its edges; fits at 16:9 and 21:9,
   1280×720 and 1920×1080, Interface scale 100% and the largest, both looks, longest names with 4 slots; no
   per-frame allocation.
5. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/unity.sh check`; `tools/unity.sh test EditMode
  "BattleEnd|Spoils|Equipment|Results|Shop"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/results-gear-review`, developer saves only: a battle that wins gear,
  rows show a value without visiting a shop first; look at the pictures yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/results-gear-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/results-gear/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks, follow-ups and the owner-check line. Commit it last
(`git add -f` for REVIEW.md only, then commit it), then stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git (no pictures, no game text, no price tables); clean the boxes after (`--host x-left clean --all`,
  `--host x-boss clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
