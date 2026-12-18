You review lane B552 remiem-door-emblems in /data/projects/ffx-unity-wt/remiem-door-emblems (branch
lane/remiem-door-emblems, head bd904617e: code 90909e8d5, tests 6b065ebe9, docs 70029f938, reach a1104f196, merge
of ffxu-dev 8da72e209 at 2b17697b1, then the REPORT). Work only in this worktree. Effort: high.

Read docs/lanes/RULES.md, the brief docs/lanes/briefs/B552-*.md, .scratch/remiem-door-emblems/ROUND2.md and
.scratch/remiem-door-emblems/REPORT.md. Then review `git diff ffxu-dev...HEAD` (EffectOverlay.cs,
EffectDrawView.Rendering.cs, EffectRenderPasses.cs, ClassicEffect.shader, ClassicScreenEffects.shader,
CameraModes.cs, ViewShotSelfTest.cs, EffectOverlayTests.cs, docs). Fix what you find (commit each fix with a test that
fails before it), and review it for:

1. The rule. Every depth-tested effect draw that writes no depth is now pulled toward the camera by
   max(16 steps of a 24-bit depth buffer, 0.05 world units), as a share of its own distance. Check:
   - which draws it reaches: only depth-tested, no-depth-write overlays, in both looks, field and battle? Find the
     other effect families that match the flags (decals, ground effects B354, fire, water, pyreflies, battle
     effects, screen effects) and say whether pulling them is right or can now draw them through things in front;
   - an effect behind a thin wall or a character standing 0.05 units in front of it: does it now poke through? At
     8 units the floor is 0.6 % of the distance; at 1000 units? Work out the worst case in world units at the near
     and far planes the game uses, and test one case where a real occluder sits just in front of an overlay;
   - reversed-Z vs OpenGL depth (Vulkan and OpenGL Core both ship); is the pull right in both, and in the shadow,
     depth-normal, SSAO and reflection passes, or only the main colour pass?
2. The tests. The lane fixed its own close-range test bound: the 0.05-unit floor applies close up, the share bound
   only from 128 units. Confirm the tests still catch an oversized pull: plant a pull 10x too big (and one with the
   floor removed) and check each test that should fail does. "TheCardsMaterialCarriesThePull" and
   "TheShaderPullsTheVertexByAShareOfItsDistance" failed against the old shader; are they testing behaviour or just
   text in the shader file?
3. Cost: the vertex pull is per-vertex shader math; is any per-frame C# work or allocation added
   (EffectRenderPasses, EffectDrawView)? No per-frame work when nothing changed.
4. ViewShotSelfTest.cs is 744 new lines. Is it a self-test that belongs in the product, behind the usual
   --selftest/--view-* flags, off by default, with no cost when off? Is anything in it a hack only for this lane?
   CameraModes.cs changes: does normal play see any change?
5. Vulkan note in the REPORT: at 27 units Classic, `always` differs by 14,742 px, cause unknown. Is it the pull? Say
   what you find.

Checks:
- `tools/unity.sh check`.
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`, then `tools/unity.sh test EditMode "<filter>"`
  covering EffectOverlay, Effect*, ClassicEffect, GroundEffects, Fire, Pyre, Water and any class you touch. Report
  total/passed/failed/skipped from the result XML.
- Live: through `tools/xleft.sh` (x-left first), developer saves only, with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/review-remiem-door-emblems`: the lit door from developer save 104 as the
  REPORT says (one OpenGL Core and one Vulkan still), plus the sweep `7 15 27` (drawing changed). Look at every still
  yourself. Clean your run folders afterwards.

Rules:
- Never push, never run tools/wt.sh land, never edit the main tree (/data/projects/ffx-unity).
- Never open ~/.config/unity3d/ or owner saves.
- Never use pgrep -f, pkill -f or killall; kill only PIDs you started.
- Before each commit:
  1. restore any re-saved Settings/*.asset and ProjectSettings/*.asset;
  2. run `git checkout -- unity/FFXUnity/Packages/`;
  3. git add;
  4. run `python3 -I tools/check-privacy.py`;
  5. commit with no attribution lines.
- Merge ffxu-dev if it moves.

Finish by writing .scratch/remiem-door-emblems/REVIEW.md:
- line 1: `land`, `land with follow-ups` or `do not land`;
- line 2: `reviewed head <sha>`;
- then findings, fixes with commits, the planted-regression results from point 2, the worst-case pull numbers from
  point 1, checks with numbers, follow-ups, and an owner check line (the lit door at 2574x1347).
Commit it last with `git add -f`. The working tree must be clean afterwards. Send the first line of REVIEW.md, the
head sha and the filter you ran to "ffx-unity" with SendMessage, then stop.
