land with follow-ups

Must: none.

Should:
1. tools/blender/macalania/wall_seep.py:519,523 — default `ledges=3`, but the shipped mesh header records "0 ledges, 0 candles" (`maca03-wall-seep.txt` line 2; it was made with `--ledges 0`). Scenario: a maintainer reruns the documented command with defaults and silently overwrites the tuned plain sheet with a ledged/candled piece whose candles were never placed or cleared. Fix: default `ledges` to 0, or write the exact reproducing command in the header/docstring.
2. Runtime/Look/Flora/FloraHeroes.cs:204,464 — statics `_table` and `Parsed` cache file contents forever and are not reset by `RealDataIsolation.ResetRuntime` (RULES: new statics loaded from real files must join that reset). Scenario: `Load()` under one `--hero-dir`/arg set, or `MeshOf` for a name, is reused by a later test/run with different files. Fix: add `ResetForTest()` clearing both and call it from `ResetRuntime`.
3. Runtime/Look/Flora/FloraHeroes.cs:417-429 — `FloorClearance` strides vertices (default 600 samples). Scenario: a thin candle tip or seep tongue, the lowest point, falls between sampled indices and a piece passes `clear=` while an unsampled vertex sits on the walk floor. Fix: sample all vertices (once per room on the worker; the shipped meshes are <5k verts) or conservatively test the low vertices by bounds.
4. Runtime/Look/Flora/FloraHeroes.cs:161-182 — `ParseMesh` silently ignores any line not starting `v`/`t`. Scenario: a generator format change (new record type, renamed prefix) ships a truncated/garbage mesh that still parses. Fix: error on unknown non-comment records, as placements do.

Nit:
5. Runtime/Look/Flora/FloraHeroes.cs:378 — snow's kind range `GroundSoil..GroundIce` includes `GroundCrystal` (14). Mostly harmless (saturation gate), but reads wrong; list kinds explicitly.
6. Runtime/Look/Flora/FloraHeroes.cs:307-317 — `Wall` falls back to the ice skin, the exact failure `wall_seep.py` documents (lake ice read teal on the wall). Refusing the piece would be safer than wearing the wrong skin.
7. Tests/EditMode/FloraHeroesTests.cs — good rule coverage (parsing, skin choice, clear distance, shipped files), but `ApplyData`/`QueueDraws` lifetime, frustum culling, and Classic-off gating are untested; a negative triangle index and the >65535-vertex rejection are also uncovered.

Checked and sound: units/matrix (metres ×10 ×scale, test asserts it); skin choice prefers light blue over blue rock and never sky/water/light; no-skin and no-walk-mesh rooms draw nothing; heroes are gated by `_on`/`HeroesOn` so live Classic and pinned Classic draw nothing, and are cleared on room drop and disposed on quit with GPU meshes cached by name; per-frame draw allocates nothing (reused frustum planes/blocks, UV scroll refreshed in place); nothing touches colliders, walk mesh, camera collision or game state; `--hero-dir` is dev-build gated; C# is C# 9-safe; meshes are our own seeded Blender output (headers/counts verified: 4854v/9204t and 3356v/6326t, indices in range) with no game data or home paths; the `+heroes` cost phase keeps crystal/lake deltas correct by turning each layer on only from its own phase onward.

## Delta review c4f9e44d1..d47fc08e9 (glm54)

Must: none.

Should:
1. `Runtime/Look/Flora/Resources/FloraHero.shader:101,120-123` — the ice hue is read from `saturate(Curve(...))`. `Curve` lifts about 2.1x, so any lit channel past about .47 clamps at 1 before the hue is taken. Scenario: a bright or emissive skin (snow, a glowing crystal, a bright room) gives `meanLit` and `roomLit` near (1,1,1): `meanHue` is neutral, `hueC` grey, and the piece loses the room's colour, maca03 and maca05 are mid-lit and pass. Fix: take the hue from the unclamped lit colour (`max(Curve(x), 0)` for `meanLit` and `roomLit`), keep `saturate` on `roomSeen` and `fogSeen`; retake the two near shots after.

Nit:
2. `FloraHero.shader:100-102,134` — with `ice=1` (both shipped pieces) `roomSeen` costs a `Curve`, a `Fog` and a second `FfxuMapShadow` and is then discarded. Fix: branch on `_Ice` (uniform) and compute only the half that is drawn.
3. `Runtime/Look/Flora/FloraHeroes.cs:54`, `Foliage/README.md:165-166` — the `Ice` doc ("from the room's sky (1) rather than its lit texture (0)") is 3a675a2ea's rule; since fb78432b4 the skin's lit mean gives the hue and the sky only the level. "About two thirds of the sky's brightness in the core" is also before `shadeK` (.56-1) and the `here` factor (.62-1). Fix: reword both.

Checked and sound: every division has a floor; a black or unset mean, texture or sky gives dark or neutral ice, never NaN; `pow` inputs are saturated; `_Ice` and `_Core` are clamped in the parser and the shader; `HeroTexel` keeps its three taps and no loop; nothing backend-specific was added. The C# delta is the `ice` key alone (tested at .25, -2 and the bare default 1); the round-1 fixes all stand (`ResetForTest` from `RealDataIsolation.cs:182`, every vertex in `FloorClearance`, unknown mesh records refused, `Wall` never wears ice) and `wall_seep.py` now defaults to `--ledges 0`. Still gated by `HeroesOn` (`FoliageRuntime.cs:1553`): Classic draws nothing. `icicle_fringe.py` is seeded, reads no game or user file, and the documented command with its defaults (seed 5) wrote a file identical to the shipped one (`cmp` clean). The mesh: 7,399 vertices, 13,840 triangles as the header and REPORT say, indices 0..7398, no zero normal, colours 0..1, LF only, only `v`/`t`/`#` records. C# 9, IL2CPP-safe; `check-privacy.py` clean. Not run: Unity, tests, players. The maca03 seep takes the ice rule by default (`wall` skin, no `ice=0`): the look fb78432b4 tuned, not a defect.

Verdict: land with follow-ups.
