# Review and fix B331 light-flicker-1x (agy Gemini 4 Neon)

You own the independent review of lane B331 `light-flicker-1x`: the worktree `/data/projects/ffx-unity-wt/light-flicker-1x`
(branch `lane/light-flicker-1x`). The implementer reported `ready 6ba7fc6d4`; its report is
`.scratch/light-flicker-1x/REPORT.md`; the brief is `docs/lanes/briefs/B331-light-flicker-1x.md`. The diff is
`git diff ffxu-dev...6ba7fc6d4` (15 files, +1929/-50): a runtime classifier `Runtime/Effects/FlickerLightClassifier.cs`
that picks flickering field-program lights and plays them on the wall clock (×1) while "Flickering lights at normal
speed" is on, wired into `EffectDrawView.AtOne.cs`/`.Rendering.cs`, `EffectView.cs`, `EffectReplacements.cs`, plus a
census self-test (`FlickerCensusSelfTest.cs`) and `FlickerLightRuleTests`.

The owner's bug: in `mtgz07` the lights flicker too fast at ×4; they should run at 1× like the fire does. The lane's
census picks 570 effects in 96 rooms.

## Do

1. **False positives are the main risk.** A rule that slows the wrong thing to 1× breaks the game at speed: an effect
   that a script waits for, a story effect, a Save Sphere, a moving glow, water, a teleport pad, a door glint.
   - Read the census table in the report and pick the rooms where the count looks high or odd: at least `ptkl10`
     (44), `znkd07` (36), `klyt05` (22), `znkd03`/`znkd10` (19), `lchb07` (18), `guad06` (16), `hiku08` (15) and
     `bsvr03` (14). For each, find out what those effects are (look at them live at ×1 and ×4 on x-left) and say whether
     each is a light that flickers or loops in place. Anything that isn't: tighten the rule, and add a test.
   - Check the rule's numbers (`MinCv = 0.035` looks low; the 1.5 u drift, `addShare` cuts). Is a slowly breathing
     glow, or noise, being picked?
   - Check that nothing a script or the field code waits on is put at 1× (AlwaysAtOne's contract: things the game sets
     stay at game speed), and that the classification is stable: the same effect is not picked in one visit and not in
     the next.
2. **Look at it.** On x-left, from the head you review, in both looks: `mtgz07` at ×1 and ×4 (the bug), plus three of
   the rooms above, at ×4 with the setting on and off. Lights at the ×1 rate; walking NPCs, water, bubbles and story
   effects at ×4; no pop, double-draw or flash when a light is picked mid-room or when you press F7.
3. **Cost.** The classifier reads every captured effect's vertices. Measure main-thread work with it on vs off at ×4 in
   a busy room (e.g. `ptkl10` or `guad06`), `--exclusive` ≤300 s: mean, p95, p99, and `AllocCounter` bytes per frame.
   Cut it if it is more than about 0.1 ms or allocates on a steady frame.
4. Fix what you find, each fix as its own commit with a test where one fits.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "AlwaysAtOne|RoomAnim|Effect|TextureAnim|Fire|FlickerLightRule"`.
- Live (fresh `tools/unity.sh build linux64`, `tools/xleft.sh --host x-left sync`): the room-anim self-test in
  `mtgz07` in both looks; `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/light-flicker-review tools/xleft.sh --host x-left sweep
  7 15 27` exact.

## Finish

Write `.scratch/light-flicker-1x/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then the false-positive audit (room, effects, what they are, kept/dropped), fixes with commits, what you saw live,
  cost, checks, follow-ups, and the owner-check line.

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/light-flicker-review`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - `--exclusive` at most 300 s, windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
