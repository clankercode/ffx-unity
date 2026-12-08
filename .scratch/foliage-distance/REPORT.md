ready dd9a3e5c

**Cause.** Foliage sets up over frames and is revealed at once. The room-change cover is the game's fade filter (slot 4). StateView3D holds the old room while characters load, and the fade-in runs meanwhile. So the room showed before its foliage.

**Fix.**
- A covered room holds the game (pause and sound) until its foliage is ready (cap 2 s, 6 ms per frame).
- `ScreenFilterView.HoldBlack` keeps the fade black, even an empty slot, while a room waits (cap 3 s).
- A partly drawn fade on first look counts as covered.
- Classic, Off and rooms without plants never wait.
- Every distance is 2× with the far fade kept. `--foliage-distance-scale` changes it live.

**Pop-in frames, before → after.** bsil00 71→0 (hold 826 ms), bsil02 24→0, bsil03 37→0, bsil01 161→0, bsil05 27→0, bsil06 63→0, bsil07 49→0, bsvr00 72→0, bsvr00 from the hut 77→0 (517 ms), klyt00 0→0, kino04 5→0, luca06 22→0, mihn00 walked 0→0. A mihn00 arrival by `--foliage-jump` shows 54: the debug jump draws no fade.

**Distances** (High/Low): grass 400/220→800/440, cover 300/180→600/360, bushes 420/240→840/480, underwater 460/280→920/560, detail 175→350, vines 380/240→760/480, joints 240/150→480/300. The mote cap (220) is unchanged.

**Cost** (x-left `--exclusive --foliage-distance-ab=15`, 2 rounds, ms, 1×→2×):

| Room | Main mean (p99) | GPU mean (p99) |
|---|---|---|
| klyt00 | 3.359 (6.696)→3.339 (6.645) | 3.387 (4.903)→3.388 (4.923) |
| bsil00 | 2.748→2.751 | 2.882→2.883 |
| bsil02 | 1.637→1.633 | 2.245→2.248 |

Within noise.

**Pictures** (`.scratch/foliage-distance/pics/`): `popin-before-after.jpg`, `beach-bsil00-far-1x-2x-diffx8.jpg`, `kilika-klyt00-far-1x-2x-diffx8.jpg`, `beach-map-bsil-*-dist-*`.

**Files.**
- `Look/Foliage/`: `FoliageRevealHold.cs` (new), `FoliageRuntime.cs`, `FoliageSelfTest.cs`, `README.md`
- `Effects/`: `ScreenFilterView.cs`, `EffectRenderPasses.cs` (shared)
- `Setup/LoadingScreen.cs`: 2 lines (owned by B95/B106)
- `FoliageRevealHoldTests.cs` (new)
- `docs/dev-tools.md`

**Tests.**
- `tools/unity.sh check`: ok.
- `tools/unity.sh test EditMode "Foliage|Flora|LoadHold|LoadingScreen|ScreenFilter|Effect"`: 163 of 167 passed, 0 failed, 4 skipped.
- Full EditMode before the merge: 2030 of 2040 passed, 0 failed, 10 skipped.
- `tools/xleft.sh --host x-left sweep 7 10 11`: 3/3 PASS.
- The hut run's FAIL is the existing "no plant in bsvr04" check (a 2D interior).

**Lua.** It stayed in C#: this is engine timing and render-pass code. Nothing was exposed.

**Left in `.scratch/`.** `foliage-distance/` (logs, census, pics, 11 MB), `xleft/` (30 MB), `sweep/` (10 MB). The run folders on both boxes are cleaned.
