# Review and fix B381 baaj-underwater (agy Gemini 4 Neon, high)

You own the independent review of lane B381 in `/data/projects/ffx-unity-wt/baaj-underwater` (branch
`lane/baaj-underwater`). The implementer reported `ready 3e8ee20a3` (head b0d12db66); its report is
`.scratch/baaj-underwater/REPORT.md` (pictures in `pics/`, clips in `clips/`, runs in `runs/`); the brief is
`docs/lanes/briefs/B381-baaj-underwater.md`. The diff is `git diff ffxu-dev...HEAD`.

The lane's fix: in an "overlay" underwater room with a known water surface (bjyt02), the Remastered underwater look
(bend, grade, fog, caustics, motes) is held below the surface per pixel (`_UwGate`, `Wet(world)`, ±3 units soft band,
eased as the eye crosses the surface); fully underwater rooms keep today's look. A dev census tool
(`--underwater-census=DIR`) and `--underwater-gate=off` for A/B. It found no FFXU cause for the bjyt08 flashing
(the look there is 0.024 strong; Remastered flickers less than Classic).

## Do

1. Merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **The gate.** Read `UnderwaterLook.shader`, `UnderwaterParams.cs`, `UnderwaterSense.cs`: is `Wet()` right for
   the sky (far plane), for transparent/2D layers without depth, for the eye exactly at the surface, at ×1/×2, under
   OpenGL depth (reversed-Z, MSAA resolve), and does the early-out really skip all work above the surface? Can the
   gate stay set after a room change, a battle, F7 look switch, or a load into a fully underwater room?
3. **The census and the bjyt08 verdict.** Check the census rules (cell flash = >3/255 there-and-back in 2 frames)
   could see the owner's "flash a bit" (also single-frame overlay drops at speed, which B93 hides by kind); run one
   bjyt08 walk yourself at ×2 in Remastered and say if anything flashes. Is the 0.024 → 0 look-off step visible?
4. **Tests fail first** on ffxu-dev's code (revert runtime files in a scratch commit, run, restore).
5. **Pictures.** Look at the lane's bjyt02 pictures yourself and take one each (above/under, both looks) on the
   final head; say what each shows.
6. **Cost.** GPU and main-thread mean/p95 in bjyt02 before and after (the gate should not cost more).
7. Fix what you find, each fix its own commit with a test that fails before it. The census tool is dev-only: check
   it can't run in a release build or write outside its folder.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Underwater|Caustic|Fx|LiveLook|Water"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/baaj-underwater-review`, developer saves only.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/baaj-underwater-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/baaj-underwater/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f` for
REVIEW.md only, then commit it), then stop. Clean your run folders on both boxes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any owner save; never
  load or copy an owner report's saves.
- Long jobs run in the background; wait on their exact PID and keep working. Don't end your turn while jobs run.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Players only via `tools/xleft.sh`; `--exclusive` (windowed runs only) at most 300 s.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
