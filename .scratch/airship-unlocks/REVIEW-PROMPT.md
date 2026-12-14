# Review and fix B355 airship-unlocks (agy Gemini 4 Neon, high)

You own the independent review of lane B355 in `/data/projects/ffx-unity-wt/airship-unlocks` (branch
`lane/airship-unlocks`). The implementer reported `ready f97945f1b`; its report is `.scratch/airship-unlocks/REPORT.md`;
the brief is `docs/lanes/briefs/B355-airship-unlocks.md` (owner: a plugin on the airship screen to see and unlock the
discoverable destinations, Search coordinates and passwords). The diff is `git diff ffxu-dev...HEAD` (27 files, about
2700 lines: native `cheats.rs` read + frame-boundary unlock + a dev-only clear seam, Mod API 17
`ffxu.airship.destinations()`, `show = "password"`, `ffxu.cheats.unlock_airship`, bundled mod `airship-helper`
off by default, `AirshipHelperSelfTest`, `ModdingApi17Tests`).

Claimed save layout (from `hiku2100.ebp`): found bits in `SaveData + 0xc81` (`u8[2]`, discoverable mask `0x07f5`:
6 Search + 3 Password); the 3 Password destinations also set bits in `SaveData + 0x451` (0x0080, 0x0100, 0x0200).
Story/superboss bits 1, 3, 11 and the visited bits are never touched.

## Do

1. First merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. Save state: is an unlock byte-for-byte what the game writes when you find the place in play (every write the
   script does, not only these two words: other flags, counters, the destination list's order, achievements or
   trophies, anything Rikku/Cid say only once)? Check `hiku2100` and any other script that touches these bits. A
   save after an unlock must load and play normally; finding a place by hand after unlocking it must not break.
3. Gating: refused with a reason when cheat mods are off, `cheats = true` missing, in battle, during a room change,
   a save or a load; applied at the frame boundary; one log line and one toast per grant. Is the dev-only clear
   seam (`ffxu_dev_clear_airship_destinations`) unreachable from Lua and from a player build's menus?
4. Mod API 17: API 16 and older mods see nothing new; read-only tables really are read-only; budgets and caps
   (B62/B91 rules) apply to the new calls; no per-frame allocation in `update` while the window is idle.
5. Windows: helper on the NavMap and beside the password dialog at 16:9 and 21:9, both looks (look at
   `.scratch/airship-unlocks/shots/`); hidden after landing, in battle, in cutscenes, under the Esc menu; clicks on
   the helper never reach the game's menu underneath; keyboard/pad focus stays in the game's dialog.
6. Privacy: no game text, names or passwords in git (only ids, offsets, message numbers); run the privacy check.
7. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Modding|Airship|NameEntry|Cheat|BattleInfoTests|HudAnimAvoidanceTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-unlocks-review`, developer saves only (`--devsave=108`):
  the self-test flow, a save after an unlock and its reload, one unlocked destination flown to.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-unlocks-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/airship-unlocks/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks, follow-ups and the owner-check line. Commit it last
(`git add -f` for REVIEW.md only), then stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git; clean the boxes after (`--host x-left clean --all`, `--host x-boss clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
