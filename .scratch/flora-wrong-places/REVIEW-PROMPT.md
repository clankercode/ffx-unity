# Review and fix B295 flora-wrong-places (high effort)

You own the independent review of lane B295 `flora-wrong-places`: the worktree
`/data/projects/ffx-unity-wt/flora-wrong-places` (branch `lane/flora-wrong-places`). The implementer (Opus) reported
`ready 032c521f6` (report commits up to 4012fd0db); its report is `.scratch/flora-wrong-places/REPORT.md`; the brief
is `docs/lanes/briefs/B295-flora-wrong-places.md` (owner reports: greenery on the Oasis desert sand, flora in Via
Purifico's stone tunnels, flora blocking a Via Purifico cutscene view). The diff, `git diff ffxu-dev...HEAD`
(18 files, +329): `FloraBiome.cs` (`IsDesertRoom`), `FloraMoss.cs` (`IsSandSurface`), `FoliageRules.cs`
(`AllowsSeaFlora`), `FoliageRuntime.cs`, `Foliage.hlsl` + 6 shaders (`FloraViewFade`), `FoliageSelfTest.cs`,
`tools/foliage-census.py`, docs, `FloraWrongPlacesTests.cs`.

## Do

1. **The rules are general, not a room list.** Read `IsSandSurface`, `IsDesertRoom` and `AllowsSeaFlora`. Say what
   each keys on (texture colour? room data? walk mesh?), and find false positives and negatives over the census:
   22 of 224 rooms change. Look at the census diff yourself (`census-before.json` vs `census-b295.json`) and list
   every room that lost or gained flora; for each one not in the owner's reports, say whether the change is right
   (pictures for any doubtful one). Besaid, Mi'ihen, Kilika, Macalania woods, Calm Lands, Gagazet slopes must keep
   their greenery.
2. **Gagazet's underwater cave (mtgz06/07) lost its seabed plants.** Decide if that is right (a natural cave pool) or
   a false negative of `AllowsSeaFlora` ("open water only"). If it is wrong and the rule can be fixed generally and
   cheaply, fix it; otherwise write it as a follow-up with the cause. Pictures before/after.
3. **`FloraViewFade`.** It fades flora near the camera in all 6 shaders. Check it is cheap (no new texture reads),
   correct under MSAA, the shadow and depth-normal passes (no shadow of a faded plant left hanging, no SSAO hole), in
   first-person and third-person cameras, and in cutscenes. Check the cutscene in owner report 3 (bvyt10) shows no
   flora wall.
4. **Classic unchanged.** Classic draws no FFXU flora: confirm nothing in the change runs or costs in Classic.
5. **Dev flags.** `--flora-legacy-b295` and `--foliage-any-state` are dev-only and documented; they do nothing in a
   normal run.
6. **Tests.** Each fails without its change: run one mutation yourself. Rerun the gates yourself.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Flora|Foliage|Underwater|Water"`.
- Live on x-left from the head you review (`xleft.sh sync`): bika00 and bvyt10 Remastered, plus one green room
  (bsvr00 or mihn02), with pictures you look at yourself; cost (GPU + main thread, mean + p95) in bika00 against
  ffxu-dev.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/flora-wrong-places-review tools/xleft.sh sweep 7 15 27` stays exact.

## Finish

Write `.scratch/flora-wrong-places/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, the census room list with verdicts, checks, follow-ups, and an owner-check text
  (including the Gagazet cave answer).

Commit it last (`git add -f`, `.scratch/` is ignored) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/flora-wrong-places-review`.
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
