land with follow-ups

# Review: B539 map-fog-angles (lane/map-fog-angles @ 2f374b911, incl. a99b189e5)

Read-only review of `git diff ffxu-dev...HEAD -- unity/` (10 files, +409/-32), plus the lane's matrix-p3 logs and sheets.
No blocking bugs found. With `FFXU_MAP_FOG` off, every shader is unchanged: all new code is inside `#ifdef FFXU_MAP_FOG`,
and the `#else` aux path in MapSurface is untouched. Nothing in the HLSL can produce NaN or divide by zero:
`length(toEye)` is clamped at 1e-3, `sinE` at .14 (path ≤ 243 units, `exp` argument ≤ ~8.5), and the soft-reveal
weights sum to 1. The B397 fade still works because MapFogRevealSoft reads the same animated smooth texture. The B501
volume is neither rebuilt (`wallsStale` gated) nor drawn. Fog paint is dev-only (`BuildFlavor.IsDev` in PaintFogBits),
writes only the view's copy `_fogBitmap`, and never writes to the game. The lane's matrix (omeg00/sins02/sins04/omeg01,
both looks, pitch 24 and 88) passes: 0 leaks, 0 hidden, shapeShare .44-1.00. EditMode on the brief's filter (result
XML U3859VKK): 133 passed, 0 failed, 1 skipped.

## Findings (most severe first)

1. **Faded geometry comes back as mist, but only where unexplored.** `MapSurface.shader:103-106`. The relief fades to
   `_MapBack` by `fade`, but the mist is then mixed in at full `mist` weight with the tone only `fade*.6` toward back.
   Take geometry the map deliberately fades (`fade` .9: ≥ 70 above the floor, ≥ 220 below it, or at the edge of reach).
   Unexplored, it gets mist ≥ .30 (the floor), and up to ~.6 below the floor at the top pose. That leaves ~14-28 %
   mist tone (the mist tone is itself only 46 % toward back at fade .9). The same geometry explored is 90 % back colour. So unexplored far/deep geometry reads *brighter* than
   explored, which inverts the hierarchy. The big pale shapes along the bottom of `sheets/omeg00-remastered-p3.png`
   (steep and steep-side poses) look like this. Fix: scale the mist by `(1 - fade)`, i.e.
   `mist *= 1 - fade` before the lerp, or lerp the mist tone fully to `_MapBack` by `fade`. Keep aux w as it is.
2. **The census no longer tests what it claims.**
   - **Leak test passes by construction.** The census marks a pixel only where `fogVis < .5`, and on such pixels
     `ShapePresence` keeps w < .475, so leaks is 0 for any colour the shader draws. Nothing checks that unexplored
     pixels lost their texture or hue. The thing that now hides detail is the colour path
     (`lerp(relief, col, fogVis)`, MapSurface.shader:104), and it is unguarded.
   - **Hidden test cannot fail.** `CensusShows` (`MapSelfTest.cs:1117`) fails only on w < -.5, and nothing writes a
     negative w now that the volume is off. Revealed ground seen across unexplored ground can be up to ~91 % mist
     (pitch 24, path ~85 units) and the census still reports hidden = 0.
   - **The mid pose is not censused.** The census runs only at `steep` and `top` (`MapSelfTest.cs:1067`). `README.md:339`
     says "top, mid (45°) and low poses ... FAIL on ...", but mid (the owner's 45° complaint) is only a picture.

   Fix:
   - (a) Add `"mid"` to the census poses, or correct the README.
   - (b) Make the hidden direction judge a revealed fragment's own w, e.g. `w < .5 * (1 - fade)`, or
     `w < .45 && groundReveal > .5`.
   - (c) Optional: give the leak direction a colour test. At census pixels, compare the normal-pass colour against
     the relief/mist palette by chroma, so removing the relief lerp fails.
3. **The frontier band lights whole walls, not a line.** `MapCommon.hlsl:138-148`, used at `MapSurface.shader:108`.
   `MapFogFrontier` depends on xz only. A wall or overhang standing within ~±13 units of the edge (Classic: ±1/3 texel;
   Remastered: similar on the soft reveal) is painted .62 mint over its height, until `fade` takes over at 25-70 units.
   From a low orbit that can read as a lit wall along the staircase. In Classic it is a bright 40-unit staircase from
   the top. Suggest weighting by `saturate(n.y)` or by height above the floor (`1 - saturate(h / 12)`) so the band
   stays on the ground. Otherwise add an owner check at low orbit in both looks.
4. **The --map-jump pre-check waits 60 s on every refusal.** `MapSelfTest.cs:116-119`. The loop retries any non-empty
   refusal, including permanent ones (a refused room, a bad entrance). A wrong `--map-jump` now fails after 60 s
   instead of at once. The comment says "as FallingWaterPlace does", but FieldPyreflySelfTest.cs:163 waits only on
   `FfxGame.MapJumpChecking`. Fix: retry only on `MapJumpChecking` or the paused refusal text, and fail at once on
   anything else. Not a hang: `Late()` still bounds it.
5. **Explored walk layer is not under the mist curtain.** `MapWalk.shader:55,86`. The floor grid, rim and gates scale
   alpha by `fogVis` only, so explored grid behind an unexplored mist curtain (low orbit) draws at full strength over
   the misted surface. Small, but it contradicts "soft curtain". Owner check, or multiply by
   `1 - .55 * MapFogMist(...)`. That costs 3 taps per walk-layer pixel.

## Title gate (check 4)

`MapSelfTest.cs:96-97` applies to every map self-test (shots, bench, chest, primer, fog check/clip/walls, drawer
replay). None of them can usefully start in `/map/titl/`: no minimap, and BugReports.NoPicture treats it as no picture.
A run with no devsave now waits for the deadline, then fails with "the minimap never showed: level /map/titl/...". That
is a clear failure, not a silent hang. OK.

## Shared surfaces (check 5)

Minimap, room map and Esc still all go through `MapRenderer.Draw` / `DrawStill` with the same keyword, `_MapEye` and
fog globals, so all three get the new look. The only other aux readers are the composite (negative-w mist term, now
always 0) and MapWalk (`behind` dimming). Unexplored geometry now writes aux depth, so explored walk strips behind
unexplored relief get the `_Width.z` dimming. That is consistent with how explored geometry already behaves. No
breakage found.

## Nits

- **PaintFogForChecks:** `MapView.cs:815-825` does not recompute `_fogWalkableRevealed`, so the logged summary is
  stale. omeg00: "10 cell(s) ... bits=39 walkable=11/446", with walkable unchanged from before the paint.
- **Stale comments:**
  - `MapCommon.hlsl:56-57`: "the fog volume grown to the room's bounds hides it"; the clamped edge-cell relief does
    that now.
  - `MapCommon.hlsl:67`: 22 units is ~half a 40-unit cell, or ~1.1 smooth-mask texels, not "half a mask texel".
  - `MapCommon.hlsl:102`: "walk-layer presence"; MapWalk does not use ShapePresence.
  - `MapComposite.shader:51-54` and `MapWalk.shader:83-85`: still describe the fog volume, and those branches are
    now dead.
- **Misplaced doc comment:** `MapSelfTest.cs:1136-1149` has two `<summary>` blocks in a row. The "shape kept" doc
  attaches to `CensusMarked`, and `CensusShapeKept` has none.
- **CensusMarked:** a revealed layer that is heavily misted (> .91) or faded (> .5) writes w < .5, so it counts as
  census-marked. It cannot leak, but it inflates baseline and shaped slightly.
- **DrawFogVolume** is "kept switchable", but only from code. Switching it on mid-room does nothing until the next
  bitmap change, and switching it back on later draws whatever meshes were last built. No player path reaches it.
  Fine as dead-but-safe; consider deleting the B501 volume code in a later tidy.
- **Slab census:** MapSlab has no `_MapFogCensus` branch (pre-existing), so slab-only fog rooms get no census, and
  shape kept is never measured there.
- **Reveal flash:** in Remastered, a cell mid-fade (B397) passes r ≈ .5 over much of its area, so newly revealed
  ground flashes mint for ~0.5 s. That may be wanted; worth one look in a walking clip.

## Tests (check 7)

These pin real behaviour:

- `FogVolumeIsOffAndNotBuiltByDefault` (no walls, and a repeat SetFog is a no-op)
- `CensusShapeKeptNeedsTheFragmentItselfAtAFaintStrength`
- `CensusMarkedNeedsTheMagentaFragmentToOwnTheAux`
- `ShapePresence...`

`GroundMistComesOnlyFromUnexploredGround` pins the C# twin `MapFog.Mist`, which runtime code never calls. Its only link
to the shader is `MistConstantsAreSharedWithTheShader`: a regex on the three `#define`s plus string greps for the
ShapePresence body and `.14`. `MapSurfacesDrawUnexploredGeometryInsteadOfDiscardingIt` is a whitespace-stripped source
grep, and breaks on harmless reformatting. Acceptable given EditMode has no GPU. The live census is the behaviour pin
for the shader, which is why finding 2 matters.

IL2CPP / C# 9: fine (static local function, patterns, no new generics over value types). Per-frame allocations: none
added (PaintFogBits returns early at radius 0; the census strings are self-test only).

## Lead note (2026-12-18 15:4x)

This review was read-only, on 2f374b911. The lane then fixed all five findings and the nits in a859e2044 and widened
the jump retry in 87aef5b4f. It merged ffxu-dev (e5fed438e), and its matrix p4 on x-left passes at pitch 24/45/88 in
both looks. EditMode (brief filter) is 137/0/1. The lead checked the p4 sheets: omeg00 in both looks. The pale
far/deep floor shapes from finding 1 are gone, unexplored ground reads as dim relief under mist at every angle, and
explored ground keeps its mint. Landed at 219c8d9d5 with the follow-ups listed in REPORT.md.
