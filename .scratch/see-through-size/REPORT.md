ready 774fbcd8

# Lane B104 `see-through-size`

Branch `lane/see-through-size` at `774fbcd8` (commits `dd31e91f`, `f94eb25c`, `35744ae2`, merged `ffxu-dev` `51725ba5`).

## Rule
- **On-screen ellipse** (`SeeThrough.hlsl`, `ThirdPersonView.cs`, `SeeThroughFade.cs`): replaces the world-space cone with an aspect-matched NDC ellipse centred on the leader's chest (`radius = sqrt(4 * share / pi)` using camera basis `right/tanX`, `up/tanY`, `forward`), keeping the same on-screen share at any zoom, FOV or aspect. Keeps the 4×4 Bayer screen-door, `SeeKeep = 0.25`, a soft 30% edge (`SeeEdge = 0.30`), and the `0.45h` depth margin + ramp short of the chest so the leader stays whole.
- **Floor guard**: surface normal (`cross(ddx, ddy)` with vertex-normal fallback, oriented toward the camera) keeps upward-facing surfaces (`up` smoothstep `0.45..0.65`) at or below `feetY + 0.15h` (blend band `0.25h`) whole; walls, trunks, pillars, hut/house roofs and ceilings fade. Passed from `ClassicSurface.hlsl` and `FloraMossSurface.hlsl`.
- **Setting**: `CameraModes.cs` adds `See-through size` under `Scenery in the way` (`Small` 20% / `Half the view` 50% default / `Large` 75%). Game mode and all other cameras receive radius `0` (off). Documented in `docs/dev-tools.md`.
- **Why C#/HLSL**: per-fragment shader clipping and `RenderPipelineManager.beginCameraRendering` globals run in the render loop, so the work stayed in HLSL/C# (no Lua API added).

## Checks & test totals
- `FFXU_UNITY_MIRROR=1 tools/unity.sh check` (at `35744ae2`): `FFXU compile ok`.
- `FFXU_UNITY_MIRROR=1 tools/unity.sh test EditMode ThirdPersonViewTests`: **18/18 passed, 0 failed, 0 skipped** (shader/C# arithmetic drift, 20%/50%/75% screen shares + centre/edge, zoom/FOV/aspect invariance, floor guard vs walls/roofs/ceilings, leader + 70° pitch margin, radius 0 off).
- `FFXU_UNITY_MIRROR=1 tools/unity.sh build linux64` (at `35744ae2`): `Succeeded (0 errors)`.
- Post-merge (`ffxu-dev` `51725ba5`, zero overlap with our code/shader files) Unity check not re-run due to `.scratch/HOLD-UNTIL-1745.md`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Box cleanup: `tools/xleft.sh clean --all` (658M) and `--host x-boss clean --all` (423M).

## Pictures (`.scratch/see-through-size/`, before `dd31e91f` vs after `35744ae2`, Classic & Remastered)
- **Besaid village (`map 17`, huts/palms/floor)**: `before/besaid-{classic,remastered}-y{026,335}.png` vs `after/m17-{classic,remastered}-y{026,335}-half.png`.
- **Kilika residential (`map 46`, thatched house/boardwalk)**: `before/kilika-{classic,remastered}-y178.png` vs `after/m46-{classic,remastered}-y178-{small,half,large}.png` (all three sizes).
- **Indoor (`map 96`, Kilika Temple Hall, column/floor)**: `before/indoor-{classic,remastered}-y206.png` vs `after/m96-{classic,remastered}-y206-half.png`.
- **Menu row**: `after/menu-classic.png`.

## Left in `.scratch/see-through-size/` & notes
Kept `PROMPT.md`, `REPORT.md`, `before/` (8 PNGs) and `after/` (13 PNGs) cited above (38M); removed `.scratch/unity-mirror`, `.scratch/xleft`, logs and `.build/player`. Known: none (floating ferns in Kilika Remastered are B100). Also wrote `/data/projects/ffx-unity/.scratch/build-waits/see-through-size.md`.
