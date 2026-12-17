You are the independent reviewer (and fixer) for lane B501 map-fog-walls in
/data/projects/ffx-unity-wt/map-fog-walls (branch lane/map-fog-walls, ready 5de6dff40, report 5739cd58f).
Work only in this worktree. Merge ffxu-dev first if it moved, and keep both sides.

Read first: docs/lanes/RULES.md, the brief docs/lanes/briefs/B501-map-fog-walls.md, and
.scratch/map-fog-walls/REPORT.md. Diff: `git diff ffxu-dev...HEAD` (Map/MapFog.cs, MapRenderer.cs, MapSelfTest.cs,
MapView.cs, MapCommon.hlsl, Resources/MapFog.shader, MapComposite/MapSurface/MapWalk shaders, MapFogTests.cs,
MapSelfTestArgsTests.cs, Map/README.md). The lane took six rounds; the last root cause was the fog volume's ground
lookup reading the pixel's NDC from the vertex shader (raw projection) while the rasterizer used the GPU projection
(y-flip), so walls sampled the mirrored pixel's ground. The fix reads SV_POSITION in the fragment, with
MapRenderer.FogGroundNdc/FogGroundPoint shared by the shader, the census and the tests.

Lead's picture check (pictures/before/omeg01/zoom2-cla-top.png vs pictures/after7-omeg01/zoom2-cla-top.png, and
after7-omeg00/zoom2-rem-top.png): right. Before = a flat slab over the corridor; after = the walked corridor a dark
band under YOU, a wall at the unrevealed edge, cloudy fog elsewhere. The lead accepts the omeg01 classic-88 6-texel
sliver (share 1.2e-5) as a follow-up; do not loosen the discard threshold for it.

MUST FIX before land: the branch commits game frames. `.scratch/map-fog-walls/pictures/cross/*.png` (six files:
classic-24-cross, classic-24-leakmask, remastered-24-cross, remastered-24-leakmask, remastered-steep, verdict-side)
are pictures of the game's map and must not be in the repository (RULES: nothing of the game in git). Remove them
from the tree with `git rm --cached` in a new commit (keep the local files), and check that no other tracked file
under .scratch/map-fog-walls/ is a picture, frame or game-derived dump (`git ls-files .scratch/map-fog-walls`). Note
it in REVIEW.md; the lead will also purge them from history before landing if needed, so say which commits added them.

Review hard, then fix what you find (commit each fix, red test first where it is code):
1. Correctness of the fragment NDC: SV_POSITION minus _MapViewport, divided by the viewport size, with the y flip on
   every graphics API (Vulkan, OpenGL, D3D11/12; UNITY_UV_STARTS_AT_TOP and _ProjectionParams.x). Is the shared
   formula right when the map draws into an offscreen RT vs the back buffer, at any viewport offset, with MSAA, and in
   the minimap (Minimap uses the same shaders?) as well as the full map?
2. Do the shader and the C# helpers really share one formula (tests pin the shader source text: is that a sound
   contract or will a harmless edit break it)? Is the headless contract test a real red/green on the old code?
3. The six rounds left instrumentation: MapSelfTest grew 556 lines, -diag tints, census masks. Is any of it on in
   normal play, does any of it allocate or cost per frame when the map is open, and is it all behind flags? Anything
   dead that should go?
4. The fog's look: cloudy noise in unrevealed areas, revealed ground clear, walls only at the reveal edge. Is the
   discard/strength threshold one named constant with a reason? Classic and Remastered both right?
5. Cost: map open GPU and main-thread work before/after (mean, p95). The fog volume is a new pass: what does it cost
   at 1080p and 4K?
6. Checks: tools/unity.sh check; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` starting from
   `MapFog|MapRenderer|MapView|MapSelfTest|Minimap|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`
   (widen it if it misses a changed test class), then tools/unity.sh test EditMode with it. Write the final filter to
   .scratch/map-fog-walls/filter.txt. After any code fix: re-run the lane's census (omeg00, omeg01, sins02 at pitch
   24 and 88, both looks) as REPORT describes, with FFXU_XLEFT_DIR=/data/shared/ffxu-runs/map-fog-walls, developer
   saves only. PID 2496191 / 1664712 are the owner's players; never touch them.

Rules:
- Never push, never run tools/wt.sh land, never edit the main tree.
- Run players only via tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs. Never end your
  turn to wait.
- Developer saves only; never open ~/.config/unity3d/.
- Before each commit: restore any re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/; git add;
  python3 -I tools/check-privacy.py; commit. No attribution lines.
- Clean both boxes at the end (FFXU_XLEFT_DIR=/data/shared/ffxu-runs/map-fog-walls tools/xleft.sh --host x-left clean
  --all, same with --host x-boss).

Finish with .scratch/map-fog-walls/REVIEW.md:
- line 1 `land`, `land with follow-ups` or `do not land`;
- line 2 `reviewed head <sha>`;
- then findings, fixes (with commits), checks with numbers, an "Implementer quality (DeepSeek-Flash)" section (what
  the lane did well and badly over its six rounds), follow-ups (the classic-88 sliver, the booster-tap note), an
  owner-check paragraph (open the map in Omega Ruins and a walked multi-level room: revealed corridor clear, walls at
  the reveal edge, fog looks like fog; both looks; tilt to the steepest), and the paths of any new stills.
Commit it last with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head sha and the
filter you ran. Then stop.
