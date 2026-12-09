ready 190d8ade

# B167 blitz-fixes

Commits: 91337713 (text units, pitch, name gap, ABI size), 0cf67a89 (walk-mesh switch kinds), 190d8ade (story walk confirms).

## Fixes
1. Halftime rows (347): one shared cause for all game text. Pen columns were FFXU units; now PS2 units scaled by
   the design frame (MessageView.cs:159 PenScale, Markup Points). Multi-line blitz windows take the game's line pitch
   (16/416 of the frame, :169 GameLinePitch; Window.SetGamePitch :1046; MenuList.cs:75 RowHeight) and frame padding.
   Also touches: save-sphere stats, bltz0201 standings, azit0600 lists, place-name lists (67 events with pen codes).
2. Results digits (212): same pen-unit fix; Lv/EXP columns sit past the names at every size.
3. Recipe: docs/dev-tools.md:1083 adds --blitz-match-speed=4 --blitz-drill=0, seconds 1700 / timeout 1800.
   --blitz-sizes now also pictures halftime and results (BlitzSelfTest.cs Sizes per visit).
4. Devsave 28 walk: two causes. (a) Walk-mesh switch kinds 0x30..0x3f resolve through g_ChrIdMapTable, which
   lchb13 sets to close the dock (48-52); click-to-move treated them as open. New native ffxu_walk_kind_map
   (abi/map.rs:118), MapData.cs:37 KindBlocksPlayer, WalkMeshNav.SetKindMap, refreshed before every click/path/talk
   (ClickToMoveController.cs:1210) - every room with switch triangles. Leader now reaches 3.3 units (was ~20 short).
   (b) Worker 33 is type 3: the scene is its talk entry (2), not entry on touch; the point step now presses Confirm
   on arrival (BlitzSelfTest.cs:442).
5. abi/blitz.rs:35 const assert BYTES == 384 + 2 tests; C# BlitzTests.TheWireRecordIs384BytesEndingWithTheStatRows.
6. JP name gap: MessageView.cs:198-200, 6 pt for bare right-anchored Remastered names (:1190); Classic unchanged.

## Checks
- native clippy/build/install OK; test 386/0/2 (+2 abi::map, +2 abi::blitz).
- unity check: FFXU compile ok. EditMode Blitz|MessageView|MessageText|ClickToMove|Minigame 83/83 (+7 new).
- x-boss devsave 24 recipe as written: PASS (room 62, 212 x2, 347, field control back). 32 halftime/results pictures
  (16:9, 4:3, 21:9, 1440p, both looks): .scratch/blitz-fixes/pics/match24/090-116, 202-213.
- x-boss devsave 28 story recipe: PASS (trigger on Confirm 1, lchb0601, match, results, back to room 124);
  pictures .scratch/blitz-fixes/pics/story28b/.
- tools/xleft.sh sweep 7 15 27: 3/3 PASS, 3 exact map/update matches.
- Both boxes cleaned.

## Left
- Recipe docs for the story chain describe the Confirm step; no in-game behaviour change for type-3 triggers.
- Remaining pictures reviewed by sample (4 of 32 looked at closely).
