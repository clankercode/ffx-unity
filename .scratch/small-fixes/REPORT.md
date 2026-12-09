ready 37b4572b

# B163 small-fixes: report

Branch `lane/small-fixes`, worktree `/data/projects/ffx-unity-wt/small-fixes`. Commits, oldest first:

- `9b5a80f6`: game yes/no windows stack Yes over No on the right (shop, equipment).
- `694c0ff7`: game speed ×1 while a timed mini-game runs.
- `ca33793a`: texture videos play on room screens (luca08 cafe was white).
- `974a5dad`: the game camera draws with the game's near plane (lchb13 teal sheet).
- `37b4572b`: merge of `ffxu-dev` (57 commits, clean). This report is committed on top of it.

Evidence pictures are in `.scratch/small-fixes/pics/` (not in git).

## 1. Game speed ×1 during timed mini-games (`694c0ff7`)

**Cause.** No rule existed: the game speed stayed at the player's setting through the Jecht Shot and other timed
mini-games.

**Fix (whole class, not just the Jecht Shot).** A native observer (`minigame.rs`, `ffxu_minigame_state`) reads the
game's own markers each update:

- the PC speed booster's excluded maps: blitzball, the Sin chase, Home's escape, and magic;
- an open Overdrive window;
- a field worker whose script sits in a loop polling `PadIsHeldRaw` / `PadIsPressedRaw`. A census of every event
  script finds only the Jecht Shot and the Thunder Plains.

`PauseView` (with `MinigameSpeed`, a pure rule) drops any speed above ×1 to ×1 and shows a toast. It gives the
player's speed back two seconds after the mini-game ends, unless the player changed it in between. The saved
setting is never written.

**Checked.**

- `MinigameSpeedTests`, including `JechtShotAtX2DropsToX1AndTheSpeedComesBack`, and the native minigame tests.
- Live ×2 check **not done**. The owner's swin02 save (`ffx_124`) loads into lchb02, not into the Jecht Shot, so it
  cannot start the mini-game from a command line. The 120 s ×2 run on x-boss loaded cleanly and logged no drop,
  which is correct outside a mini-game. The owner check below covers the live case.

## 2. Shop yes/no stacked as in the game (`9b5a80f6`)

**Cause.** The game's `TOMenuDrawYesNoWindow` draws the first choice (Yes, cursor 0) above the second (No, cursor 1),
and up/down toggles between them. FFXU's shop drew No | Yes side by side. The equipment HP warning drew Yes | No
centred.

**Fix (all game yes/no windows).** One helper, `GameYesNo`, stacks the buttons in the game's order on the right.
The shop and the equipment page both use it.

**Checked.** `ShopTests` and `EquipmentPageTests` cover layout and cursor mapping in both views.

## 3. Texture videos: the luca08 movie plays in both looks (`ca33793a`)

**Cause.** The game plays its soundless `*_480.webm` movies on room geometry through a second movie player
(`PhyreScene_textureVideoLoad`). It draws them as a VFX segment that samples the effect texture `VideoTexture`
(flags 0x40000). `MovieView` dropped those opens, so the effect pass drew the segment as an untextured quad: white.

**Fix.** `TextureVideo` (new) plays the open texture video from the local movie cache. It pauses with the game and
follows the game speed. The effect pass samples its picture for `VideoTexture` draws: form 4, movie colour times
vertex colour, opaque, with the sRGB picture converted back in `ClassicEffect.shader`.

**Census.** From the event scripts, the rooms that open texture videos are luca01, luca04, luca08, lchb00-04, lchb08
and swin02.

**Checked.**

- luca08 (owner save 127): plays `save22_480` in both looks. Pictures `luca08-before.png` (white),
  `luca08-after.png` (Remastered) and `luca08-classic.png`.
- lchb01 (owner save 158), the second room: `WithoutEvent_480.webm` opens and is ready (640×480, 19.8 s, looping).
  The save's camera does not face the screen, so `lchb01-after.png` shows the room without it.
- swin02 (owner save 124): that save loads into lchb02, so this room was not reached.
- `TextureVideoTests` (4).

## 4. No underwater tint in the dry room lchb13 (`974a5dad`)

**Cause.** The tint is not FFXU's underwater pass: water bits are 0 there and the underwater look never switches on.
It is the room's own light-shaft effect, `lchb13-fp8`: four additive One/One draws, technique 1, 24 vertices with
2 real triangles. Those triangles pass between 0.5 and 1 unit in front of the camera.

- The game's camera (PhyreScene `+0xdc` PCamera, near at `+0xb8`) uses near = 1, so it draws almost none of them:
  about 3% of the view.
- FFXU hard-coded `nearClipPlane = 0.5` ("the snapshot exposes far only"), so it drew them over 69% of the view.
  That is the teal sheet cut on a diagonal. It showed in both looks because the camera is shared.

**Fix (every room and effect).**

- New native export `ffxu_camera_near` reads the game camera's near plane. It is exposed as `FfxGame.CameraNear`.
- `StateView3D` draws the game camera with that near plane (`NearFor`):
  - unknown → 1;
  - floored at the old 0.5, because the census found mtgz00 reading under 0.01 for one frame while its camera
    changes, which would cost the depth buffer its precision against a far plane of 65,536;
  - capped at 100.
- FFXU's own camera modes (free, third person, first person) keep 0.5.
- The underwater sense's `ViewShare` now clips at the projection's near plane (z ≥ −w) instead of only in front of
  the eye. The sense therefore measures what the camera actually draws.

**Checked.**

- lchb13 (owner save 133), update 260, x-boss:
  - Before: fp8 "covers 0.69" in the probe; teal sheet in both looks (`lchb13-u260-remastered.png`,
    `lchb13-u260-classic.png`).
  - After: fp8 no longer appears among the big draws. Only `lchb13-fp6`, the room's ordinary light shaft, remains,
    unchanged at 0.25-0.38. The picture is clean in both looks (`lchb13-u260-final-*.png`).
  - Side by side: `lchb13-remastered-ba.png` and `lchb13-classic-ba.png`. Mean colour went from (83,116,112) to
    (66,60,51).
- How the other rooms were checked (census): a log line on every change of the drawn near plane, plus the probe's
  big draws, over 18 developer saves (1, 5, 11, 15, 21, 27, 33, 40, 45, 52, 60, 67, 75, 82, 90, 97, 104, 110), two
  battles (devsave 7 Garuda 8,0,4; devsave 12 34,0,0) and lchb13.
  - In every room and battle the game's near plane is 1, so the old 0.5 was wrong everywhere. Effects closer than 1
    no longer draw, as in the game.
  - The one exception is mtgz00 (devsave 90): a one-frame dip to under 0.01 and straight back to 1, now floored.
  - No new big draws appeared. The big draws that remain are the rooms' own full-view effects (bjyt02-fp22,
    sins09-fp10, maca03, hiku08, nagi00), all in rooms where they belong.
- Sweep `tools/xleft.sh sweep 7 15 27` on x-left: 3/3 PASS, exact map and update, means 9.4 / 6.9 / 6.7 (all ≤ 12).

## Cost

- Near plane: one native call per frame (three pointer reads in the arena) and no allocation. Not measurable
  against frame noise, so it was not benchmarked.
- `ViewShare`: one extra plane clip only for triangles that cross the near plane. It runs only in the underwater
  sense and the dev probe.
- Texture videos: one Unity `VideoPlayer` decoding 640×480 while a texture-video room is open, nothing elsewhere.
- Mini-game observer: one native read per update.

## Files

- Native:
  - `native/ffx-unity-core/src/abi/map.rs` (`ffxu_camera_near`)
  - `src/minigame.rs` and `src/abi/minigame.rs`
  - `native/include/ffx_unity_map.h` and `ffx_unity_core.h`
- C#:
  - `Interop/FfxGame.Map.cs`, `Interop/FfxGame.Minigame.cs`
  - `Runtime/StateView3D.cs`
  - `Runtime/Effects/EffectDrawView.cs`, `Runtime/Effects/EffectDrawView.Rendering.cs`
  - `Runtime/Shaders/Resources/ClassicEffect.shader`
  - `Runtime/Media/TextureVideo.cs` (new), `Runtime/Media/MovieView.cs`
  - `Runtime/UI/GameYesNo.cs` (new), `Runtime/UI/Shop/ShopView.cs`, `Runtime/UI/FieldMenu/EquipmentPage.cs`
  - `Runtime/UI/MinigameSpeed.cs` (new), `Runtime/UI/PauseView.cs`
- Tests:
  - `MinigameSpeedTests`, `ShopTests`, `EquipmentPageTests`, `TextureVideoTests`
  - `UnderwaterTests`: new `ViewShareClipsAtTheNearPlaneNotTheEye` and `TheGameCameraDrawsWithTheGamesNearPlane`
    (9 cases)

## Tests

- Native `tools/native.sh test`: 365 passed, 2 ignored in core, every other crate green, game-gated tests ran
  (0 skipped). The export was checked with `nm -D` after the merge.
- Full EditMode before the merge: 2213 total, 2203 passed, 0 failed, 10 skipped.
- After merging ffxu-dev (native rebuilt and installed):
  `Shop|MessageView|GameSpeed|UserSettings|MovieView|Underwater|TextureVideo|MinigameSpeed|Viewport|StateView`
  127/127.
- Sweep 7 15 27: exact, 3/3.
- Cleanup: owner save copies deleted on both sides; x-left and x-boss cleaned with `clean --all`.

## Owner checks

1. **Jecht Shot at ×2** (swin02, S.S. Winno): set ×2, start the Jecht Shot. Expected: a toast says ×1 for the
   mini-game, and ×2 comes back about two seconds after it ends. The same should happen in blitzball and when
   dodging lightning on the Thunder Plains.
2. **Shop yes/no**: buy something at O'aka or any shop. Expected: Yes above No, on the right; up/down moves between
   them. The equipment HP warning looks the same.
3. **luca08 cafe screen** (save 127): the screen plays a movie in both looks (F7), not white. The Luca dock and
   stadium hall screens (luca01/04, lchb00-04/08) and the S.S. Winno sphere screen (swin02) should play too.
4. **lchb13 locker room** (save 133): no teal sheet in either look. The light shafts look like the room's normal
   lighting. Nothing close to the camera should vanish in any other room; with a free or third-person camera, walls
   still clip at the old distance.

## Follow-ups

- A live ×2 Jecht Shot check needs a save inside the S.S. Winno deck scene. Owner check 1 covers it until one exists.
- A picture of a second texture-video screen needs a save whose camera faces the screen (lchb01 opens and decodes
  its video, but the save looks away).
