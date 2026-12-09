ready f9c58b09

# B192 `ko-ragdoll` — KO ragdolls sinking through distant/uneven battle floors

## Root Causes & Fixes
1. **Distant battle arenas had no floor collider (`kino02` owner bug):** `RagdollDirector.EnsureWorld` placed its `4000×40×4000` `BoxCollider` at `(0, floorY, 0)` instead of centering it under the arena. On Mushroom Rock Ridge (`kino02_00`, `Z = 3177..3248`), `kino03_10` (`Z = 3140..3294`), and `test00_01` (`Z = 3244..3270`), fighters stood >1100 u outside the collider; KO'd bodies fell straight through `Y = 300.49` without floor friction to tip them over and were repeatedly snapped back upright waist-deep (`lowest -8.05`, 5–35 rescues).
   - **Fix:** `RagdollFloor.FloorBoxPose` (`unity/FFXUnity/Assets/FFXU/Runtime/Battle/Ragdolls/RagdollFloor.cs:133-140`) and `RagdollDirector.EnsureWorld` (`unity/FFXUnity/Assets/FFXU/Runtime/Battle/Ragdolls/RagdollDirector.cs:572-655`) center the floor box horizontally on `_arenaCentre` (`span = max(4000, radius * 4)`).
2. **Party-height averaging & visible-mesh offset:** Averaging party `a.Position.y` put lower fighters underground inside the 40-u box in 11 staggered underwater formations (`stbv00_12`: Yuna `37` vs avg `50`) and missed slightly raised visible ground (`kino03` `300.0 -> 300.48`, `hiku15` `35.0 -> 35.5`).
   - **Fix:** `RagdollFloor.ComputeArena` (`RagdollFloor.cs:93-127`) uses the minimum grounded party foot Y (ignoring >40 u outliers); `RagdollFloor.SampleVisibleFloor` (`RagdollFloor.cs:159-380`) snaps base ground to solid opaque upward-facing map triangles directly beneath grounded party feet, excluding `DobjKind == 1` sky shells, `renderQueue >= 2450`, water shaders/names, `FFX_ALPHA_TEST` foliage, `_DstBlend > 0.5`, and `_ZWrite < 0.5`.
3. **Multi-stage shifts & stepped/sloped arenas:** `_floorSet` never refreshed across elevation shifts (8 formations >2 u, e.g. `znkd08_00/01`), and stepped/sloped arenas (`slik02`, `mtgz08`, `hiku15`, `lchb07`, `kino02/03`) lacked raised-ground collision.
   - **Fix:** `EnsureWorld` (`RagdollDirector.cs:587-648`) refreshes when no bodies lie or the map/stage shifts, adds a compact upward-wound local `MeshCollider` (`<= 2048` raised tris only, vertex-normal-aware for negative-scale parts) when raised ground exceeds `1.25 u`, and updates per-body height via `FloorAt` (`RagdollDirector.cs:210-220,408,675-680`).
4. **Underground rescue snap:** `Bounds()` lifted by `floor + 0.15 * rig.Size - hips.y`, leaving upright legs buried.
   - **Fix:** `RagdollFloor.RescueLift` (`RagdollFloor.cs:146-151`) and `RagdollDirector.Bounds` (`RagdollDirector.cs:673-684`) re-query `FloorAt` lazily on stepped arenas and lift by `max(0, max(floor + 0.15 * rigSize - hipsY, floor + 0.5 - lowestY))`.
- **Ruled out:** Battle rigs (`c001`–`c006`) are not refused for high-detail/retargeting; ×1 and ×2 step identically via `RagdollClock`; `--look=classic` disables ragdolls (`RagdollDirector.On == false`).

## Battle-Map Census (96 fields / 90 unique maps [51 BM + 39 FM] / 863 formations + 18 GLB meshes)
- **Before:** 3 formations completely outside `[-2000, +2000]` (`kino02_00`, `kino03_10`, `test00_01` -> no floor); 24 elevated land formations (`|Y| > 1`, up to `300.48`); 11 staggered underwater formations (spread up to `35 u` in `genk09_00`, `33 u` in `stbv00_12` -> lower allies inside floor box); 8 multi-stage shifts >2 u.
- **After:** Every formation has an arena-centered floor snapped to visible ground; live checks across `kino02` (×1/×2), `kino03`, `slik02`, `stbv00_12`, and `bsil05_a` settle at `lowest -0.01..0.00`, `hips 1.6..1.9`, **0 rescues**, clean get-up/hand-back (`0.01–0.78 u`).

## Before / After Pictures
- `kino02` (×1, Sinspawn Gui): `.scratch/ko-ragdoll/before/kino02/02-lying.png` (hair poking out of dirt, `lowest -8.05`, 5 rescues) -> `.scratch/ko-ragdoll/after/kino02/02-lying.png` (Tidus flat on dirt, `lowest 0.00`, 0 rescues) & `.scratch/ko-ragdoll/after/kino02/09-after.png` (real KO: Yuna `0/475 HP` flat on dirt, Tidus revived).
- `kino02` (×2): `.scratch/ko-ragdoll/before/kino02-x2/02-lying.png` (`lowest -7.99`, 11–35 rescues) -> `.scratch/ko-ragdoll/after/kino02-x2/02-lying.png` (`lowest 0.00`, 0 rescues).
- `kino03` (×1): `.scratch/ko-ragdoll/before/kino03/02-lying.png` (`lowest -8.05`, 6–15 rescues) -> `.scratch/ko-ragdoll/after/kino03/02-lying.png` (`lowest 0.00`, 0 rescues).
- `slik02` (×1, raised deck `50.0` + stairs up to `62.53`): `.scratch/ko-ragdoll/before/slik02/02-lying.png` -> `.scratch/ko-ragdoll/after/slik02/02-lying.png` (`lowest 0.00`, 0 rescues, 434 raised tris).
- `stbv00_12` (×1, underwater Yuna at `Y=37`): `.scratch/ko-ragdoll/after/stbv00_12/02-lying.png` (`floor 37.00`, `lowest -0.01`, 0 rescues).
- `bsil05_a` (×1, flat arena): `.scratch/ko-ragdoll/after/bsil05/02-lying.png` (`floor 0.00`, no extra MeshCollider, `lowest 0.00`, 0 rescues, hand-back `0.01 u`).

## Checks (verified on `8e0e984c`, code-identical to `f9c58b09`)
- `tools/unity.sh check`: **`FFXU compile ok`**.
- `tools/unity.sh test EditMode "Ragdoll|Battle|Anim"`: **248/248 passed**, 0 failed, 0 skipped (`7.60 s`).
- `tools/unity.sh build linux64`: **Succeeded (0 errors)**.
- Classic look (`--battle=27,0,0 --look=classic`): exit 0, 0 exceptions, `RagdollDirector` inactive.
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS** (`7`: mean `9.317`, `15`: `6.903`, `27`: `6.667`; median `6.903`, worst `9.317`).

## Cost (`x-left --exclusive`, 1920×1080 fullscreen Vulkan, RX 5700 XT RADV, `kino02` 3 KO vs 0 KO)
- **3 KO (ragdolls on, 1537 frames, 192 fps):** main-thread work **3.415 ms** (p95 **5.017**, p99 5.448), render thread **1.569 ms** (p95 **1.951**, p99 2.157), GPU **3.586 ms** (p95 **3.910**, p99 3.922), frame gap 5.208 ms (p95 6.307).
- **0 KO (ragdolls off, 1528 frames, 191 fps):** main-thread work **3.518 ms** (p95 **5.434**, p99 5.910), render thread **1.532 ms** (p95 **1.979**, p99 2.105), GPU **3.601 ms** (p95 **3.909**, p99 3.921), frame gap 5.238 ms (p95 6.580).
- **Ragdoll hook time (60 fps):** 0.386 ms/f falling, 0.239 ms/f lying (under 0.4 ms budget); 0.072 ms/f uncapped, **0 bytes/frame** steady-state (241 lying + 1628 uncapped frames).
- `GPU during the run: others 0.0% on average, 0.7% at most (04:00:01 gnome-shell:0.7), over 19 samples; GPU busy 38% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 37% at most`

## Lua vs C# & Leftovers
- **C#:** Stays in C# because PhysX collision/stepping and zero-alloc `FloorAt`/`Bounds` run directly against Unity `Physics` and `MeshCollider`.
- **Leftovers:** Pre-existing intermittent `w004` weapon-grip delta (`0.60–2.50` vs `0.50` limit) from Tidus's idle-arm sway in `--selftest-ragdolls`, and 1968 B one-off log/init allocation on frame 0 of the falling phase (`0 B/f` steady-state).

## Owner Check (next build)
1. Fight **Sinspawn Gui** at Mushroom Rock Ridge (`kino02` and `kino03`) in Remastered look at **×1 and ×2**, let Tidus and Yuna get KO'd: both should ragdoll cleanly on top of the dirt with zero ground clipping, and get up cleanly when revived (Phoenix Down / Life).
2. Spot-check a raised/stepped arena (e.g. **S.S. Liki** `slik02`) and a staggered underwater battle (e.g. **Via Purifico** `stbv00_12`) to confirm bodies rest on the deck/floor and never sink or spawn buried.
3. Toggle **Classic look** (`F7` / `--look=classic`) during a KO to confirm Classic keeps the game's own KO behaviour.
