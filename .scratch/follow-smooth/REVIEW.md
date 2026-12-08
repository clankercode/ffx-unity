review follow-smooth: land with follow-ups
76671107

# Review of B146 follow-smooth

## Findings and fixes

1. **High — Mismatched battle-view updates, skipped-update offset stepping, stale per-index cache, null-game caching, and extra per-frame BodyPoint scan** (`Runtime/UI/Battle/BattlerPoints.cs:27-146`) — **Fixed in `69a6bbe4`**.
   - `BattleData.Shared.View` is read live from native memory and can advance ahead of `GameStateView.Current` (`bv.Update > cur.Update`, observed in live ×2 runs). Previously `DrawnHead` subtracted `head(U+1) - bone(U)` and cached that corrupted offset under `U+1`, baking a full update of bone motion into the head offset. Skipped updates at ×2/×4 also dropped `prior` when `o.Prev.Update != prevSnap.Update`, `Offsets` was keyed only by battler index (risking stale offsets on Sinscale respawns, Aeons, or mid-battle party swaps), `HeadElement` cached `-1` permanently if called before `GameHost.Instance.Game` existed, `Head` did not guard non-finite points, and `BodyPoint(a)` ran unconditionally even on the posed-bone path.
   - Fix: compute and cache the head point's offset in the head bone's local frame (`TryBoneBasis`, matching `Ch_OptposCalc`) only when `bv.Update` matches `Current.Update` or `Previous.Update`, keyed by `(slot, id, model)`. Transform to both `Previous` and `Current` poses and slerp-blend (`BlendOffset`) along the rotation arc; preserve scale for Aeons (`RootScale = 4`); fall back to kind-0/2 zero offset or cached body offset on bone-less models; guard `Finite`; compute `BodyPoint` lazily; never cache `-1` when `Game == null`. Added 6 unit tests + a 0-byte/frame allocation test for 10 battlers (`BattlerPointsTests.cs`).

2. **Medium — Damage-number rise/fade stepped at 30 Hz; target-hand & mod screen projection lacked NaN/unlaid-out/off-screen guards; `docs/modding.md` overstated shared point** (`Runtime/UI/BattleHudView.cs:418-449,636-688`, `Runtime/UI/BattleMenuView.cs:509-511,1386-1420`, `Runtime/Modding/ModRuntime.cs:453-471`, `docs/modding.md:268`) — **Fixed in `9f1f70db`**.
   - `BattleHudView.Pop` updated `AgeRise = n.Age * 1.2f` and opacity only on decoded snapshots (30 Hz steps); now blends age between updates (`BlendedPopAge`, including fallback pops) and honours `--follow-legacy`.
   - `BattleMenuView.PlaceFollowers` wrote `NaN` if `_root.layout` was not laid out or viewport coordinates were non-finite, and showed off-screen hands; `ProjectHand` now guards layout size, behind-camera, off-screen (`-0.1..1.1`), and finite values, and `HandPoint` honours `--follow-legacy`. `ModRuntime.Screen2` now keeps `x = y = 0` when off-screen or non-finite.
   - Updated `docs/modding.md` so damage numbers/hands are described accurately and mod authors know `ffxu.state.battlers[i].x/y` reflect frame-timed blend (`Alpha`), display aspect, and ragdoll pose rather than fixed per-update coordinates. Existing mods (`encounters`, B62/B91) remain compatible. Added unit tests in `BattlerPointsTests.cs`.

3. **High (test validity & runtime exception) — Self-test shared the fix's bone source, threw `ObjectDisposedException` during `--follow-clip`, and kept stale continuity across off-screen re-entry** (`Runtime/Modding/FollowSmoothSelfTest.cs:113-224`, `docs/dev-tools.md:908-924`) — **Fixed in `1e9b74d0`, `76671107`**.
   - `_clip.Close()` closed the CSV writer before clearing `_clip`, throwing 5–6 `ObjectDisposedException`s per clip run while draining `_clip.Pending`.
   - Added an independent smoothness check reading `SkinnedMeshRenderer.bones` (`SkeletonNode_<e>`) and renderer `bounds` directly via `StateView3D.Renderers` (without calling `BattlerPoints` or `StateView3D.DrawnBone`), calibrating `skinBone.InverseTransformPoint(head)` once on a settled matched frame, counting held frames independently, splitting motion deltas into update-boundary vs mid-update frames, and logging `bv behind/match/ahead`. Reset continuity on off-screen frames and on the single calibration transition frame (`76671107`).

4. **Why ×2 showed 4–9 px p99 in the lane's second check.**
   - Proven to be check noise (geometric lever arm), not a 1-update lag. Comparing the head tip's frame move against the neck bone origin's move (`per-frame motion vs the drawn bone`) measures `ω × r` when a monster pitches/swings its head (4.80–7.43 px p99 at 90 fps ×2). Against the independent rigid `SkinnedMeshRenderer` bone transform (`skinBone.TransformPoint(skinLocal)`), the same runs measure **0.10–0.25 px p99**, **0 held frames**, and **update-boundary move-delta p99 0.00–0.23 px vs mid-update 0.00–0.22 px** (no spike at game updates).

## Checks (at `76671107`, full EditMode at `81c0059d`)

- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "BattlerPoints|BattleHud|BattleMenu|Modding"`: **99/99 passed** (0 failed).
- `tools/unity.sh test EditMode` (full suite at `81c0059d`, before 1-line `FollowSmoothSelfTest.cs` edit): **2083 total, 2073 passed, 0 failed, 10 skipped**.
- Allocation check (`BattlerPointsTests.PerFrameHeadResolutionAllocatesZeroBytesForTenBattlers`): **0 bytes** allocated across 10 battlers × 100 frames.
- `tools/xleft.sh --host x-left sweep 7 15 27`: **3/3 PASS**, 3 exact map/update matches, 3/3 within 12/255 (median 6.896 / worst 9.243 RGB).
- `python3 -I tools/check-privacy.py`: `privacy: clean`; IL2CPP audit clean (no `Reflection.Emit`/`dynamic`).
- Independent `--selftest-follow-smooth` on `x-boss` hidden (0 exceptions on all 5 runs; independent `SkinnedMeshRenderer` p99 / max px, indep held, boundary vs mid move-delta p99 px):
  - **devsave 51, battle `34,0,4` (Thunder Plains Buer/Kusariqqu, Remastered) — `--follow-legacy` (before) → fixed (after)**:
    - `90 fps ×1`: p99 **7.32 → 0.05 px** (max 16.81 → 0.05), held **594 → 0**, boundary/mid **12.74/6.30 → 0.00/0.00 px**
    - `90 fps ×2`: p99 **13.47 → 0.18 px** (max 59.39 → 0.40), held **399 → 0**, boundary/mid **11.55/14.62 → 0.11/0.14 px**
    - `144 fps ×1`: p99 **13.85 → 0.06 px** (max 34.16 → 0.63), held **657 → 0**, boundary/mid **16.99/4.49 → 0.04/0.03 px**
    - `144 fps ×2`: p99 **15.10 → 0.11 px** (max 168.31 → 2.11), held **733 → 0**, boundary/mid **19.62/8.62 → 0.10/0.08 px**
  - **devsave 52, battle `34,0,0` (Thunder Plains Larva/Gold Element, Remastered)**:
    - `90×1 / 90×2 / 144×1 / 144×2`: indep p99 **0.25 / 0.21 / 0.13 / 0.15 px** (max 0.72 / 1.21 / 0.60 / 0.97), held **0 / 0 / 0 / 0** (game point 335 / 125 / 361 / 502), boundary p99 **0.10–0.23 px** vs mid **0.06–0.22 px**.
  - **devsave 12, battle `9,1,0` (Sinspawn Echuilles + Sinscales multi-part, 5–8 battlers, Remastered)**:
    - `90×1 / 90×2 / 144×1 / 144×2`: indep p99 **0.04 / 0.03 / 0.00 / 0.02 px** (max 0.04 / 0.58 / 0.06 / 0.15), held **0 / 0 / 0 / 0** (game point 1375 / 815 / 113 / 1472), boundary/mid p99 **0.00–0.02 px**.
  - **devsave 51, battle `34,0,4` (Classic look, `90@2,144@2`)**:
    - indep p99 **0.16 / 0.10 px** (max 0.45 / 0.64), held **0 / 0** (game point 307 / 997), boundary/mid **0.09–0.10 / 0.06–0.10 px**; observed 1 `bvAhead` frame (`0/711/1`) with no jump.
- 60 fps clip pair on `x-left` (`devsave 51`, `battle=34,0,4`, `--mods`, ×2, 0 exceptions): `.scratch/follow-smooth/review-clip-before.mp4` (351 frames, 1860×1024, 60 fps; indep p99 31.45 px, held 319) and `.scratch/follow-smooth/review-clip-after.mp4` (350 frames, 1860×1024, 60 fps; indep p99 0.65 px, held 0).
- Cost (from lane's exclusive x-left runs, noting legacy log had 1 sample of another exiting player at 47.1% while after was ≤1.1% gnome-shell): flat within noise (~+0.03 ms main work), and our EditMode check confirms 0 B/frame allocation in `BattlerPoints`.

## Owner check

In a Thunder Plains battle (e.g. Buer and Kusariqqu, Remastered or Classic, 90 or 144 fps, ×1 or ×2 speed, with the bundled `encounters` mod on and Sensor/Scan active), enemy HP bars stay locked smoothly to each moving/bobbing monster's head with no 30 Hz stepping or lag behind the model; damage numbers rise and fade smoothly, and target hands follow moving targets cleanly in both normal and First/Third/Free camera modes.

## Follow-ups

- `BattlePortraits.cs:1471` (`HeadFrame` fallback for monsters with unreadable skins) still reads unblended `b.HeadX/Y/Z` (the `Person` and `Face` paths already use posed bones).
- `BattleMenuView.cs:1382` (`PickBodies` fallback screen-box hover when async GPU ID readback is not yet ready) runs at order 100 before `CameraModes` (120); moving it to `UiFollowers` (125) would align fallback hover boxes with own cameras.
- **Field followers audit**: `MapView`/`MapMarkers` already use blended `actors[i].Root.Origin` and blended `Yaw`, `ClickToMoveController` runs at order 140 on blended `af.Root.Origin`, and `SensorView` has no 3D follower; no unblended field followers were found.
