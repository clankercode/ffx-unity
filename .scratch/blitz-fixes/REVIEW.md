review blitz-fixes: land with follow-ups
2bf37ad7

# B167 blitz-fixes: independent review (Opus high)

Reviewed `lane/blitz-fixes` at 2bf37ad7: the lane's ready head 190d8ade, plus the ffxu-dev merge 0c9ea029 (B166
anim-rig-seam, no conflicts), plus one review fix.

## Findings and fixes

1. **Fixed (2bf37ad7): the scout list wrapped onto a second line.**
   - Pen columns are now placed in PS2 units: `{07:40..bf}` → `<pos=(arg-0x40)*4·PenScale>`, at MessageView.cs:159
     and ~l.427. A column at 288-432 units is 720-1080 pt at 1280 wide.
   - The window was still capped at the old 68 % `maxWidth` (870 pt). So a line with a far column, such as
     "Bickson{07:64}Ronso Fangs{07:88}Al Bhed Psyches{07:a4}" (bltz0200 #13 and 36 entries in ordinary scout rooms),
     wrapped.
   - Census of rows reaching 300 units or more:
     - bltz0201 #27/#28: 304/424;
     - bltz0200 #33/#34: 312/432;
     - bltz0200 #4 and bltz0201 #42: 316;
     - JP bltz0201 #10: 320.
   - Fix, in `MessageView.cs`:
     - `PenReach` (l.233) finds the farthest pen column in the text.
     - `ColumnMaxWidth` (l.252) lets such a window be as wide as the game's 512-unit frame minus the edge margins,
       never narrower than 68 %.
     - `ApplyWidthLimit` (l.1204) uses it. `minWidth` is clamped to the cap.
     - `DrawTestLine` (l.979) now uses the live view's PenScale and sets PenReach (l.988).
     - Render sets PenReach for every window (l.863).
   - Windows without pen columns keep the 68 % cap.
   - Test: `BlitzTests.AColumnWindowMayBeAsWideAsTheGamesFrame` (BlitzTests.cs:400). It fails without the fix
     (the column width is under 400·PenScale).
   - Live: test line at 1280×720, 1440×1080 and 2560×1080 is on one line after the fix
     (`.scratch/blitz-fixes/review/pics/tl2-fixed/`). Before the fix it was two lines (`tl2-after/`).
2. **Text rules match the game.**
   - `{07:40..bf}` gives x = 4·arg − 0x100 PS2 units, and `{07:e1..ef}` steps by arg − 0xe0. Both are as in the
     decompiled message renderer and ffx-rust.
   - Line pitch is 16 PS2 rows → `GameLinePitch` (l.169, 27.69 pt at 720). It is used only for blitz multi-line
     windows (UsesGamePitch).
   - The 6 pt name gap, `BareNameGap` (l.197/200), applies only when bare + anchors 2/3 + Remastered. Classic gets
     0 (the r24 Classic pictures show the game's placement). `Place()` subtracts it at l.1231. `OnLook` re-places
     bare windows on F7.
3. **Click-to-move is correct.**
   - `ffxu_walk_kind_map` (abi/map.rs):
     - guards `cap < 16`, null and `running()` (l.54/86/125);
     - reads `CHR_ID_MAP_TABLE` 0x013019d8 (l.98), entries 0x30.. at 0x01301a98, which matches upstream.
   - The header `ffx_unity_map.h:20`, the Rust export and the C# P/Invoke in FfxGame.Map.cs agree:
     `int32_t(ffxu_game*, uint32_t*, uint32_t)`.
   - When the table is re-read:
     - `RefreshKindMap()` (ClickToMoveController.cs:1205) runs at each click or path start (l.418/500/532/562/577),
       so a script change mid-room is seen on the next click. r28 shows this live.
     - `InvalidateNav` (l.1216) drops the table on room change, so no stale table carries over.
     - Nothing runs per frame while idle.
   - The lchb13 talk trigger of type 3 runs entry 2. That is the game's rule for trigger types 2 and 3
     (upstream script.md).
4. **ABI.**
   - Native: `const _: () = assert!(crate::blitz::BYTES == 384)` (abi/blitz.rs:35).
   - Native size test; C# `TheWireRecordIs384BytesEndingWithTheStatRows` (BlitzTests.cs:198).
   - All three agree.
5. **Tests.**
   - Each lane fix has a test:
     - column units and line pitch (MessageView/MessageText tests);
     - name gap Remastered-only (BlitzTests);
     - switch kinds: `SwitchKindsBlockAsTheKindTheMapHolds` and
       `AClosedSwitchKindIsWalkedAroundAndAnOpenedOneAcross`;
     - kind-map native read tests.
   - My fix adds the one above.

## Checks

- **Native:** `tools/native.sh clippy` exit 0; `tools/native.sh test` 386 passed / 0 failed / 2 ignored. The
  game-gated tests ran.
- **Unity:**
  - `tools/unity.sh check`: compile ok.
  - `tools/unity.sh test EditMode "Blitz|MessageView|MessageText|ClickToMove|Minigame|MenuList|Map"`: 226 total,
    225 passed, 0 failed, 1 skipped (after the fix).
- **Sweep:** `tools/xleft.sh sweep 7 15 27` gives 3/3 PASS with 3 exact map/update matches. Mean RGB differences are
  9.248 / 6.897 / 6.667, worst 9.248.
- **Devsave 24 recipe** (docs/dev-tools.md, verbatim), both looks, on x-boss: exit 0 and
  `selftest blitz: PASS (warped match: room 62 played, room 212 shown 2x (half-time + results), field control back in
  room 0)`. Log scan: 0 errors.
- **Devsave 28 story recipe:** exit 0 and `selftest blitz: PASS (match ran in room 62 and the story returned to room
  124)`. Log scan: 0 errors.
- **Click-to-move self-test, devsave 7:** it fails at stage 0 on both builds.
  - The idle controller allocates 2672 B over 208 frames on the branch and 1920 B on ffxu-dev, where 0 is required.
  - This failure is older than the lane (ffxu-dev fails the same way), so it does not block landing, but it is a
    follow-up.
  - Open and closed switch triangles are covered by the two EditMode tests above and live by r28.

## Windows that moved outside blitzball

Pictures are in `.scratch/blitz-fixes/review/pics/`. Before = ffxu-dev, after = this branch. Both looks, 1280×720 and
1440×1080.

- **Dialogue choice (save-sphere choice, devsave UX run):** no movement. The window area differs by at most 1/255 in
  all four look × aspect pairs (`pics/ux/`).
- **Pen columns in any game text:** every `{07:40..bf}` column moved from 1 pt to 2.5 pt per PS2 unit at 1280 wide
  (×PenScale, frame-relative at other sizes). This is the game's own place. Examples:
  - The save prompt "Save current game?{07:49}Yes/No" (6 events): indent 36 → 90 pt.
  - test20 `{07:44}`: 16 → 40 pt.
  - The lchb12/test20 soundtrack list `{07:4a}`: 40 → 100 pt.
  - The bika cactuar lists `{07:43}`: 12 → 30 pt.
  - The place lists in kami0000, kino0400, mcfr0000 and bika0100 #64, and the azit0600 synthesis lists.
  - The scout lists: 144/288/400 units → 360/720/1000 pt (now on one line, see fix 1).
- **Pen steps `{07:e1..ef}`:** also ×2.5. For example, the button-legend step `{07:e4}` goes from 4 to 10 pt.
- **Line pitch:** changes only in blitz multi-line windows. Other multi-line messages, such as tutorials, keep their
  pitch.
- **6 pt name gap:** Remastered blitz bare names only.
- **Shop (ShopView) and save screen:** not affected. Neither draws through MessageView pen columns, and their row
  height is unchanged. Shop and tutorial were not pictured live; this is from reading the code.

## Follow-ups

1. Click-to-move self-test stage 0 idle allocation: 1920 B on ffxu-dev, 2672 B on the branch, 0 required. It is
   older than the lane; find the per-frame allocation in ClickToMoveController's idle path and add it to the BACKLOG.
2. A kind-map change while a walk is in progress is noticed only at the next click or path start (nit). The script
   can open a switch while the player is walking.
3. Live pictures of a shop and a multi-line tutorial with pen columns were not taken; the reasoning is from code.
   Owner check: the save prompt "Yes/No" indent and the place lists look right at 4:3 and 21:9.
4. Rows that reach 432 units are wider than 68 % at every size. If a future layout needs to leave room beside them,
   `ColumnMaxWidth` is the one place to change.
