# Review and fix B292 battle-bars (high effort)

You own the independent review of lane B292 `battle-bars`: the worktree `/data/projects/ffx-unity-wt/battle-bars`
(branch `lane/battle-bars`). The implementer (Opus) reported `ready c289cd05a` (report commit 22e63dc8f); its report
is `.scratch/battle-bars/REPORT.md`; the brief is `docs/lanes/briefs/B292-battle-bars.md` (owner reports: "???" over
Tidus at the Oasis, Magic Urn and Cid on the airship deck, Magic Urn at Evrae Altana). The diff,
`git diff ffxu-dev...HEAD` (9 files, +298): native `battle.rs` (new bit 0x80 from the actor's +0xdd9 cursor flag),
C# `BattleInfoSelfTest.cs`, `ModRuntime.cs` (`Battlers` listing), `BattleModel.cs`, `BattleStatuses.cs`,
`BattleInfoTests.cs`, `docs/dev-tools.md`, `docs/modding.md`.

## Do

1. **The rule matches the game.** The lane says the game hides any actor whose +0xdd9 flag is 0 from its target
   cursor, and that empty 0xffff monster slots stay listed. Check this against the game's own targeting code
   (ffx-rust / the decompile, read-only): where the cursor reads +0xdd9, whether any other field also gates it
   (hidden, removed, escaped, petrified-shattered), and whether reading it is safe on every battler slot (party,
   reserve, monsters, empty).
2. **Changes mid-battle.** The census says 156 slots can lose the flag (101 for good). Check the label appears and
   goes away within a frame when the flag changes (e.g. a part that becomes targetable, a monster that leaves), with
   no flicker and no stale label. B92 multipart parts (Sinscales, Gate Locks) must stay listed.
3. **Mods and API.** `ModRuntime.Battlers` and `EnemyLimitRules` now skip non-targets. Check that bundled Lua mods
   (`encounters`, `ronso-hint`, any other) still see what they need, that the docs describe the change, and whether
   the API needs a way to still list non-targets (say which, don't add one unless it is cheap).
4. **Both looks.** The fix holds in Remastered and Classic. Look at the lane's pictures in `.scratch/battle-bars/pics/`
   yourself.
5. **Tests.** Each fails without its change: run one mutation yourself (native and C#). Rerun the gates yourself.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test` (the lane got 679/0/4); then `tools/native.sh install-unity` (a
  stale plug-in hides new exports); `tools/unity.sh check`;
  `tools/unity.sh test EditMode "BattleInfo|Battle|Modding|EnemyLimit"`.
- One live battle run from the head you review (`xleft.sh sync`), Remastered, with a picture you look at yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-bars-review tools/xleft.sh sweep 7 15 27` stays exact.

## Finish

Write `.scratch/battle-bars/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks, follow-ups, and an owner-check text.

Commit it last (`git add -f`, `.scratch/` is ignored) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-bars-review`.
  Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`. `--exclusive` at most 300 s,
  windowed. Never touch windows on this machine's desktop. Clean both boxes after (`--host x-left clean --all`, then
  `--host x-boss`).
- Nothing derived from the game goes into git (no game art or text). `upstream/`, ffx-rust and the game folder are
  read-only. No GPL/LGPL.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution. If
  `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- Never push, never run `tools/wt.sh land`, never edit the main tree.
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait.
