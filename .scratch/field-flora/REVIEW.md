review field-flora: land with follow-ups
ed9e2dd3

Opus-high review of `ffxu-dev...HEAD` (14 files); ffxu-dev merged twice, no conflicts. No code fixes needed.

## Findings
- **Visibility gate, sound** (`FoliageRuntime.cs:319-441`): the seen-set only grows (`FloraBiome.cs:117`), so a rebuild runs at most once per relevant part. Polls every 2 frames only when idle and allocates only on a change. Room/parts/quality changes reset it; `DropRoom` cancels the setup, so no rebuild lands in another room. The 1.5 s timeout uses real time. Sky-only/2D rooms build at once; Classic/Off never start.
- **Biome is stable between visits**: signals (`FoliageRuntime.cs:1617-1660`) come from all parts, not only visible ones, and wind comes from the room table.
- **Nit, indoor = Field**: `Classify` returns Field at wind ≤ .05 (`FloraBiome.cs:67`), so ground-cover ferns there become tufts. Only bjyt10/dome03/dome07 have Ground mats indoors; joint ferns are already 0 there (B126). Not fixed: it matches the brief ("ferns only in jungle and forest").
- **Cost**: Field detail is filtered per item to ≈7,500 at most (mihn00 2,032). New meshes are built once per layer and destroyed (`FloraGroundCover.cs:393`, `FloraBushes.cs:207`).
- **Shaders**: tufts/clumps use `FoliageWindOffsetEx` (game-frame wind); `uv.x = -1` skips the atlas clip in Forward/DepthOnly/DepthNormals. Classic never builds.
- **IL2CPP**: no reflection; the worker touches only extracted arrays.

## Checks
- `unity.sh check`: compile ok (babe6001; ed9e2dd3: compile ok).
- `test EditMode "Foliage|Flora|KilikaFlora"`: 69/69 (babe6001), 69/69, 0 failed, 4.3 s (ed9e2dd3).
- x-boss `--devsave=32 --foliage-return-check`: PASS, mihn00 Field pre = post: ground 20, blades 6631, cover 1705 (0f/664t/1041c), bushes 855 (0f/845g), detail 2032, visRebuilds 0, passDelta 6.
- `xleft.sh sweep 7 15 27`: 3/3 PASS, exact, worst 9.208/255.

## Follow-ups
1. A live rebuild (parts appearing after setup) drops then regrows flora: one pop at most, never seen live (visRebuilds 0).
2. `--foliage-cutscene-check` failed in the lane's run ("cutscene ended before capture"), so cutscene flora rests on pictures only.
3. klyt00 setup 33.7 → 51.3 ms main (single samples): re-measure.
4. Indoor rooms with Ground mats: Field tufts vs old ferns: owner's call.
