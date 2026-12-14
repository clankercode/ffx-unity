# Review and fix B339 sin-airship (agy Gemini 4 Neon, high)

You own the independent review of lane B339 `sin-airship`: the worktree `/data/projects/ffx-unity-wt/sin-airship`
(branch `lane/sin-airship`). The implementer reported `ready 95b8ecad7`; its report is
`.scratch/sin-airship/REPORT.md`; the brief is `docs/lanes/briefs/B339-sin-airship.md` (plus
`.scratch/sin-airship/NOTE-overdrive-sin.md`). The diff is `git diff ffxu-dev...95b8ecad7`: `StateView3D.RootScale`
for mirrored roots, the new `SkinMirrorCull` (per-actor winding parity on skinned meshes with cloned materials),
`GameStateView`, `BattlePortraits` (the airship's CTB avatar keyed on icon type 0x17), `PortraitSelfTest`, one
`RagdollDirector` line, and `MirrorWindingAndAirshipPortraitTests`.

## Do

1. **Mirrored roots.** Check `RootScale` against all 8 axis-sign cases and every caller of it (rotation extraction,
   sizes, ragdolls, shadows, outlines, see-through, culling bounds): a negative scale must never flip a size, a
   bound or a light direction that used to be positive. Grep for other callers of `rotation`/`lossyScale` on actor
   roots that the fix should also cover (fix the class, not the instance).
2. **SkinMirrorCull.** Read it for per-frame allocations, material clone leaks (look switch F7, room/battle change,
   actor despawn, quit), shared-material mutation, MaterialPropertyBlock interplay with B174 backfaces and B87
   portrait outlines, and Classic vs Remastered. Its cost must be flat when no actor is mirrored (an early out, not
   a scan of every bone every frame).
3. **Airship avatar.** The 0x17 rule must cover every Cid airship fight (Evrae, Sin fins, Sin's head, Overdrive Sin)
   and nothing else; the portrait must not keep an RT or model alive after the battle.
4. **Overdrive Sin** (`ssbt03`): check the report's claim and pictures against the note; say plainly if it is fixed,
   partly fixed or not.
5. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Portrait|BattleInfo|CtbBar|Backface|Winding|Mirror|Pose|Ragdoll"`.
- Live on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sin-airship-review`, both looks: Sin's Right Fin and
  Evrae (`--devsave=106 --battle=...` as in the report), plus one mirrored non-Sin model (Gemini `--battle=79,0,2`).
  Look at the pictures yourself: the fin upright and solid, Cid's slot showing the airship.
- Owner save 530 only if a fight can't be reached by a developer save: copy
  `/data/projects/ffx-unity/.scratch/owner-2026-12-14-g/saves/ffx_530` into your run folder, pass the copy with
  `--loadpack=PATH`, never edit or commit it, and delete every copy on both boxes when done.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sin-airship-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/sin-airship/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks and pictures, follow-ups, and the owner-check line.

Commit it last (`git add -f` for REVIEW.md only) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait. If a turn
  ends on a server error, carry on from your notes.
- Players only through `tools/xleft.sh`; developer saves first; never `~/.config/unity3d/`; nothing derived from the
  game in git; clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
