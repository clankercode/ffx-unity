review fp-cutscene-lag: land with follow-ups
reviewed head e1a7d742; fix commit 24e85fd1

**Fix (1):** GameStateView.cs `Actors()` / `OwnCullApplies`: the frustum planes come from `Camera.main` as the
previous frame placed it. On a cut (`Cut`), or on the first frame an own camera draws (`_cachedOwnCamera` false),
that camera is the game's, so a character the own camera shows could pop in a frame late. Now the own-camera cull
applies only when an own camera drew the frame before and there is no cut; otherwise every game-culled character is
shown for that frame (the old rule). Test `TheFrustumCullsOnlyOnceAnOwnCameraHasDrawnAFrameWithoutACut`.

**Checks:** `unity.sh check` compile ok; EditMode "CameraCutscene|GameStateView|ThirdPerson|OpsCameras|Camera|
MissingGeo" 132/132 passed (131 before the fix + 1 test); sweep 7 15 27 on x-left 3/3 PASS, 3 exact matches, means
9.224 / 6.893 / 6.681 ms; `--selftest-ops-cameras=quick --devsave=7` on x-boss: PASS (Free, Third, First, back to Game).

**Judged from code only:**
1. Pop-in with fast turns: planes are one frame behind; the 35-unit box padding (70 wide, 12 up) covers a character
   entering the edge in one frame of a normal turn. Large bodies (Shoopuf, monsters, mounts) with a root far from
   the body could pop at the very edge: low risk, follow-up (a size-aware pad). Camera.main: StateView3D takes
   `Camera.main` as the one classic camera (StateView3D.cs:242), and CameraModes moves that camera, so it is the
   drawn one in Third/First/Free; movies and menus are UI layers, not another main camera.
2. Hidden-character consumers: cloth (ClothView:424-429), hair (PartyHairRuntime:174), ground shadows
   (GroundShadowView:306), click-to-move (:762 skips !Shown) all read `f.Shown`, so an out-of-view character is not
   posed, its cloth/hair skip a tick. A character outside the frustum casting a shadow into view loses its shadow
   (same as the Game camera, which culls the same way); hair/cloth coming back re-seeds as with the Game camera.
   Weapons/attachments follow their holder's Shown. Not measured live; follow-up if a pop is seen.
3. Leader: `LeaderSlot` exempt, `-1` when none (no exemption). On a party swap the new leader is found among the
   shown (Player flag), and the cut rule above now shows everyone for that frame, so no gap.
4. Game camera path: `shown` for `!own` is the unchanged B159 `Shows(a, magic, false, inFrustum && CulledByGameFrustum)`;
   planes still from `GameFrustumPlanes` when `widerCull`.
5. Self-test: only runs with `--selftest-camera-cutscene`; `--camera=`/`--camera-lock` act only when given.
6. No per-frame allocation: `_frustumPlanes` is a kept array; `CalculateFrustumPlanes` into it.

**Follow-ups:** size-aware padding for big bodies; a live fast-turn First person pop-in check (needs a picture, the
lead to judge). Owner check from the report stands.
