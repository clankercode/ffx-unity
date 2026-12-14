# Review and fix B338 bossbar-kill-overkill (agy Gemini 4 Neon, high)

You own the independent review of lane B338 `bossbar-kill-overkill`: the worktree
`/data/projects/ffx-unity-wt/bossbar-kill-overkill` (branch `lane/bossbar-kill-overkill`). The implementer reported
`ready b5fbab6f9` (report commit 6fd189b0e); its report is `.scratch/bossbar-kill-overkill/REPORT.md`; the brief is
`docs/lanes/briefs/B338-bossbar-kill-overkill.md`. The diff is `git diff ffxu-dev...6fd189b0e` (11 files,
+1577/-182): the killing blow's damage float for every enemy role (vanished bars, late `g_BtlNumbers`, helpers,
co-bosses, fiends) and a port of the reference mod's final overkill animation (4 styles) for bosses and fiends.

The reference is the owner's PC mod, read-only: `/data/projects/ffx-bossbars` (never edit it).

## Do

1. **Kill damage as a class.** Check every way an enemy can die or leave: normal kill, overkill, multi-target kill,
   kill by status (poison, Death, Zanmato), Bribe, Capture, escape, ejection, petrify-shatter, the last enemy of the
   battle (results start), a boss that swaps lead (`step_primary`), multi-part bosses (B92) and a battle that ends
   before the late number arrives. The float must show the real killing damage once: no doubles, no stale
   floats carried into the next battle or the next wave, no float for a miss.
2. **Holds and pools.** `HudDetachedFloatPool`, `HudFadeAnim.ShouldHold`, parent+child holds, dead-fiend head
   pinning: no leaks across battles, room changes, F7 look switch, Lua reload; nothing drawn after the battle ends.
3. **The overkill animation vs the reference.** Compare each of the 4 styles side by side with the reference at the
   same text and scale (timing, sizes, colours, ember/ray counts, burn). Real-time ms (not game speed): check ×1,
   ×2 and ×4 game speed and a paused game (Esc) mid-animation.
4. **Cost:** 0 B/frame steady state (`AllocCounter`), the animation's main/GPU cost on a boss overkill both looks.
5. Look at the pictures and clips yourself (crops of the digits, the OVERKILL label and the embers).
6. Fix what you find, each fix as its own commit with a test where one fits. Tests must fail before a fix.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BossBar|Modding|HudAnim|BattleInfo|Lua"`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/bossbar-kill-overkill-review tools/xleft.sh --host x-left sweep 7 15 27`
  exact.
- A progress build may hold the build lock: queue behind it.

## Finish

Write `.scratch/bossbar-kill-overkill/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks, cost, follow-ups and the owner-check line.

Commit it last (`git add -f` for REVIEW.md only) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in this worktree. Never edit the main tree or `/data/projects/ffx-bossbars`, never push, never run
  `tools/wt.sh land`.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait. If a turn
  ends on a server error, carry on from your notes.
- **Players:** only through `tools/xleft.sh` with `--host x-left` (or `--host x-boss`) and
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/bossbar-kill-overkill-review`; developer saves only; never
  `.scratch/owner-*` saves or `~/.config/unity3d/`; windowed; clean both boxes after (`--host x-left clean --all`,
  then `--host x-boss`).
- Nothing derived from the game goes into git.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
