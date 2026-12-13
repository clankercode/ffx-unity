# Review and fix B298 model-looks (medium effort)

You own the independent review of lane B298 `model-looks`: the worktree `/data/projects/ffx-unity-wt/model-looks`
(branch `lane/model-looks`). The implementer reported `ready 4eb855a81`; its report is
`.scratch/model-looks/REPORT.md`; the brief is `docs/lanes/briefs/B298-model-looks.md`. The diff,
`git diff ffxu-dev...4eb855a81` (10 files, +345/-3), is C# only:
- `StateView3D.cs` (`BoneDriver.AttachClipBases` / `PlaceClipRigid`: rigid attached parts placed during clip idles,
  e.g. Bahamut's wheel) and `EnemyEditor/EnemyModelPreview.cs`;
- `ClassicMaterials.cs` (opaque far kind-1 parts take queue 1990: azit04 walls, 20 rooms with the same cause);
- `ActorFader.cs` (a faded actor draws at 3600-3789, after the room's blended bands: Jecht in znkd03);
- tests `AeonIdleRigidTests`, `RoomFarShellOrderTests`, `FadedActorOrderTests`.
Item 1 (Rikku's braids) is a follow-up with no code; check its reasoning is sound, nothing more.

## Do

1. **Far queue 1990 is shared by every room (124 with an opaque far part).** Check nothing in the 1990 slot or below
   breaks: the depth pre-passes, SSAO, the sky/backdrop, Remastered fog, transparent-queue assumptions, any code that
   compares queues to 2000 (`grep -rn "2000\|RenderQueue\|renderQueue" Assets/FFXU`). Classic must be unchanged.
   Look at one or two of the other 19 census rooms live, both looks.
2. **Faded queue 3600-3789 is shared by every fading character.** Check the band can't collide with post parts
   (3790/3800), UI/overlay queues, water, pyreflies/PyreSmoke, battle FX, the B249 depth pre-pass, or a fade that
   ends (queue restored exactly). Check the ordering within a faded actor and between two faded actors.
3. **Clip rigid parts.** `PlaceClipRigid` runs per frame: no allocation, no repeated lookup; no change for models
   without rigid parts; the enemy preview's async base load can't race a model switch (stale or destroyed model).
4. **Tests.** Each new test fails without its change: run one mutation yourself. Rerun the gates yourself.
5. Fix what you find, each as its own commit with a test.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "AeonIdle|FarShell|FadedActor|ActorFade|ClassicMaterial|StateView|EnemyModel|Room"`.
- Live from the head you review (`xleft.sh sync`), hidden on x-boss or x-left: azit04 and one other census room,
  both looks; the aeon page. Pictures you look at yourself; they stay in `.scratch/model-looks/review/`, never in git.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/model-looks-review tools/xleft.sh sweep 7 15 27` stays exact.

## Finish

Write `.scratch/model-looks/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks, follow-ups, and an owner-check text.

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/model-looks-review`.
  Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`. `--exclusive` at most 300 s,
  windowed. Never touch windows on this machine's desktop. Clean both boxes after (`--host x-left clean --all`, then
  `--host x-boss`).
- Nothing derived from the game goes into git (no game art, models, text or pictures). The game folder,
  `upstream/`, ffx-rust and Steam are read-only. No GPL/LGPL.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it (keep both sides).
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait.
