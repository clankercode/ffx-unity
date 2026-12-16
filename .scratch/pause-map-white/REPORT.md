ready abef52d9b

# B471 pause-map-white: report

Lane `lane/pause-map-white`, worktree `/data/projects/ffx-unity-wt/pause-map-white`, on `dcb204fdd`.

Commits, each step its own:

| sha | what |
| --- | --- |
| 9042e5dfb | tests that fail before the fix (EditMode `PauseMapWhiteTests`, the live `--selftest-pause-map`, accessors) |
| 6ecb4b663 | docs for `--selftest-pause-map` |
| 4045e01fc | `LivePicture`, the one door, and the Esc menu's rail through it |
| bbdd5b84c | a bug report never remakes the room map's still; the room map's own pictures through the door |
| abef52d9b | the census: every other RenderTexture-fed UI picture through the door |

## The cause, reproduced first

The owner's Esc menu showed a white box where the room map belongs after Back from a sub-page
(reports 2026-12-16 16:28 and 16:29, Highroad - Agency, in a cutscene), until the menu was reopened.

The owner's log (read as text only, `player-log-tail.txt` of report 2026-12-16_1629_mihn02):

- line 1315: `ffx map: the Esc menu's still kept at 378x228 (/map/mihn/mihn02/)`
- line 1338: `audio-pause: +holder="the Esc menu"`
- lines 1339 to 1361: the focus is lost, `background: Hidden`, `game paused`, `Pause while minimized`
  held 4099 ms, then resumed
- lines 1364 and 1378: the first report is opened and saved (`2026-12-16_1628_mihn02`)
- lines 1379 and 1380: the second one (`2026-12-16_1628_mihn02_2`)
- line 1381: `audio-pause: -holder="the Esc menu" held=67606ms`
- lines 1386 and 1387: opened again, a third report

The mechanism. The room map keeps one still and frees it whenever anything asks for the same picture at
another pixel size (`MapRenderer.Ensure`). While the Esc menu stood on a sub-page, something else did
that. The Home page's `Image` kept the freed still. Back on Home, `PauseInfoView.Tick` found its box the
size it had drawn for and asked for nothing. An element drawing a destroyed RenderTexture shows what the
driver gives an empty sampler, which is white on the owner's machine.

Reproduced live before any fix (build of 9042e5dfb, the helper still inert; x-boss, GLCore, developer
save 22, stamp 20261217-012002-817707). The log lines:

```
ffx selftest: pause map: the room map was asked for the still at 278x168 while Settings is up (Home's picture shows 232x140): it was drawn; the room map's own still is now 278x168
ffx selftest: pause map: home-back-from-settings-still-remade: page Home; the rail's picture its texture was destroyed under it; the rail asks for 232x140, the room map's own still is 278x168; its box 206,215 233x140 px; the box's mean colour 0.996 (rows from the top), 0.211 (from the bottom); picture pause-map-05-home-back-from-settings-still-remade.png
```

The same 0.996 at `home-back-from-saves`, `-features`, `-parameters`, `-rename`, `-quit` and `-settings`,
and at `home-after-report`. `home-opened-again` was live again (0.189), as the owner saw.

That build's last line said PASS while listing those problems. The summary line was fixed before the
fail-first commit: it says FAIL with a count when there is a problem.

Which caller freed the owner's still is not in the owner's log (no size is logged). Two candidates:

- a bug report asking for the still while the rail reports no size, which fell back to 640x360
  (`BugReports.MapPicture`: the rail is shut, or stands on a page that hides it);
- the room map's warmer after the window was minimized for 4 s (`MapView.KeepStill`).

At 1280x720 the literal "two reports from Settings" sequence stayed healthy (each asked for 232x140), so
the live check frees the still the way any caller would: `DrawStill` at another size while Settings is up.
Both candidates are closed or healed by the fix.

## The fix

1. `LivePicture` (`Runtime/UI/LivePicture.cs`), the one door every UI picture fed by a RenderTexture goes
   through.
   - `Show(image, texture, redraw)` puts a texture on an `Image`; `Show(element, texture, put, redraw)` on
     any element by its owner's own way; `Watch(element, texture)` for an element that draws its own mesh.
   - A texture that is not live (destroyed, or a RenderTexture without its resource) is never put on.
   - A picture whose texture goes has nothing left on its element and is hidden at once: by the frame's
     tick (`Application.onBeforeRender`, hooked from the first picture's owner) or by its owner's own
     `Check`. It is asked again half a second apart, a dozen times at most, then stays hidden until its
     owner brings a live one. A texture made live again by its maker is shown again unasked.
   - An owner's each-frame call with the same live picture touches nothing (no allocation).
   - An owner handing a destroyed texture is taken as showing nothing on purpose (it is null to Unity).
2. The Esc menu's rail (`PauseInfoView`) goes through the door and asks for its map again by its own clock
   when the still it showed is gone: its box was the size it had drawn for, so nothing asked before.
3. A bug report never remakes an existing still: it asks for the still's kept size first
   (`MapView.KeptStillSize`), and only for another size when there is none yet.
4. Every other picture of the census, below.

## The census of RenderTexture-fed UI pictures

Method: every `.image =` and `backgroundImage =` in `Runtime` (29 sites), every file that names a
`RenderTexture` and puts a picture on an element, and the mesh elements fed by another class's target.

| file | picture | now |
| --- | --- | --- |
| `Runtime/UI/PauseInfoView.cs` | the Esc menu's room map | through the door; asks again by its own clock |
| `Runtime/Map/MapView.cs` | the room map's own picture (mesh), its legend icons | `Watch`, `Live` at the mesh, `Show` |
| `Runtime/UI/Battle/PortraitElement.cs` | battle portraits (mesh) | `Watch`, `Live` at the mesh |
| `Runtime/UI/Battle/SpoilsModelStage.cs` | the spoils' model stage (mesh) | `Watch`, `Live` at the mesh |
| `Runtime/UI/PartyPicker/PartyPickerView.cs` | the party picker's figures and marks (mesh) | `Watch`, `Live` at the mesh |
| `Runtime/Modding/ModHudView.cs` | the mod HUD's glass (mesh with the blurred scene) | `Live` at the mesh |
| `Runtime/UI/Battle/AeonPreviewPane.cs` | the aeon previews (6 sites) | `Show` |
| `Runtime/UI/FieldMenu/AeonsPage.cs` | the Aeons page's model picture (2 sites) | `Show` |
| `Runtime/Debug/EnemyEditor/EnemyEditorView.cs` | the enemy editor's preview (4 sites) | `Show` |
| `Runtime/Media/MovieView.cs` | the movie's picture, side fill and still (8 sites) | `Show` |
| `Runtime/UI/PcMenuBackdrop.cs` | the menus' blurred backdrop (3 sites) | `Show` by `PutBackground`, `Unbind` in `Dispose` |
| `Runtime/Setup/LoadingView.cs` | the loading screen's art (2 sites) | `Show` by `PutArt` |
| `Runtime/Setup/SetupFlow.cs` | the setup screen's sea (2 sites) | `Show` by `PutHorizon` |
| `Runtime/UI/Ui.cs` | the game's one UI | every slot let go at its end |

Not fed by a RenderTexture, so left alone (plain `Texture2D` from the game's files, a save, or a mod):
`AnywhereLoadView` (save pictures), `ArenaPage` (article diagrams), `Ui` (the save notice picture),
`MessageView` (band and "more" textures), `ModHudView.Badges` and `ModWindows` (mod icons),
`SetupFlow` line 749 (a `Texture2D` sea still).

Left as they are: three self-tests show RenderTextures in windows of their own
(`MovieFrameGenSelfTest`, `F11MovieFillSelfTest`, `Spoils3DSelfTest`). They are test displays, not the
game's UI.

## The tests that failed first

EditMode at 9042e5dfb, before the fix: 7 tests, 3 failed, `Test run completed. Exiting with code 2
(Failed).`, exit 8. The three:

- `PauseMapWhiteTests.AStillFreedWhileSettingsWasUpIsDrawnAgainBeforeHomeShowsIt`: "Back on Home with
  its box as it drew for, the rail did not ask for its map again: its picture shows a freed texture,
  which is the owner's white box" (Expected: 2, But was: 1)
- `PauseMapWhiteTests.AStillFreedOnHomeItselfIsDrawnAgain`: "the rail asked for its map again"
  (Expected: 2, But was: 1)
- `PauseMapWhiteTests.AFreedStillOnTheSettingsPageIsAlreadyDrawnAgainWhenHomeComesBack`: "Home's first
  frame back shows a freed texture" (Expected: False, But was: True)

Live before the fix: the reproduction above (the box's mean colour 0.996 at 8 of 13 pictures).

New tests: `LivePictureTests` (19: a live picture left alone, destroyed and released textures, never put
on when not live, the half-second dozen, the same dead texture each frame, an owner's own visibility, an
element with its own way, a mesh element, out of a panel and back, the slot limit, unbind, the rail with a
map that no longer comes).

## The check result lines

On the tree of abef52d9b:

- `tools/unity.sh check`: `FFXU compile ok` (logs/check-9.log)
- `tools/unity.sh test EditMode "Pause|EscMenu|Map|Minimap|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|SafeScroll|LivePictureTests|PauseMapWhiteTests"`:
  `Test run completed. Exiting with code 0 (Ok). Run completed.` (logs/test-9.log). The results file
  `.scratch/unity-EditMode.blBYNmz9.xml`: total 472, passed 469, failed 0, skipped 3 (three RigMap census
  tests, which skip without `FFXU_HD_CENSUS_DIR`, as before this lane). `LivePictureTests` 19 of 19,
  `PauseMapWhiteTests` 7 of 7.
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)` (logs/build-3.log)
- Live after the fix, x-boss hidden, GLCore, developer saves:
  - save 22 (the cutscene; stamp 20261217-020346-2884513), exit 0:
    `ffx selftest: PASS (pause map: 13 pictures, the rail's picture live at each, no box white (the brightest mean 0.212, white is 0.706))`
  - save 7 (the field; stamp 20261217-020542-2957282), exit 0:
    `ffx selftest: PASS (pause map: 13 pictures, the rail's picture live at each, no box white (the brightest mean 0.247, white is 0.706))`
  - no exception line in either log.
- The line that was the reproduction, after the fix:

```
ffx selftest: pause map: home-back-from-settings-still-remade: page Home; the rail's picture live, 232x140; the rail asks for 232x140, the room map's own still is 232x140; its box 206,215 233x140 px; the box's mean colour 0.189 (rows from the top), 0.211 (from the bottom); picture pause-map-05-home-back-from-settings-still-remade.png
```

## The pictures, for the lead to judge

I never read images. A live picture is judged by the lead.

The brief's picture (the page after returning from a sub-page during a cutscene), before and after:

- `.scratch/pause-map-white/pictures/pause-map-05-home-back-from-settings-still-remade--before.png` (box mean 0.996)
- `.scratch/pause-map-white/pictures/pause-map-05-home-back-from-settings-still-remade--after.png` (box mean 0.189)

All 13 pictures of the cutscene save, each `--before` and `--after`, in `.scratch/pause-map-white/pictures/`:
01 home-first-open, 02 settings-after-report-1, 03 settings-after-report-2, 04 home-back-from-settings,
05 home-back-from-settings-still-remade, 06 home-back-from-saves, 07 home-back-from-features,
08 home-back-from-parameters, 09 home-back-from-rename, 10 home-back-from-quit, 11 home-back-from-settings,
12 home-after-report, 13 home-opened-again.

The field save's 13 pictures: `.scratch/pause-map-white/pictures/field-devsave7/`.

The stamps' own folders under `/data/shared/ffxu-runs/pause-map-white/.scratch/` are removed by this lane's
`tools/xleft.sh --host x-boss clean --all`; the copies above are the ones to open.

## The follow-ups

1. Which caller freed the owner's still is not named: no size is logged when the room map remakes its
   still. A log line at `MapRenderer.Ensure` (old size, new size, caller) would settle it next time.
2. The window-minimize path from the owner's log (hidden for 4 s while the menu was open) was not
   exercised live.
3. A room change and a look switch while the menu is open were not exercised live. Both redraw through
   the rail's own path.
4. `MapView.KeepStill` can still remake the still at another size while the menu is open (a window or
   scale change). The door heals that on the rail's next tick, at one extra draw.
5. When the map no longer comes, the rail asks a dozen times, then the picture stays hidden with its
   frame empty until the next open, a resize or a fog revision. Before this lane the frame was hidden
   whole after the same dozen tries at an open; the two endings could be made the same.
6. `Image.image` in Unity 6000.3 hands back the last texture it was given even after `image = null` (it
   reads as Unity's null once that texture is gone). The door hides such an element, which is what keeps
   it from drawing. `PauseInfoView.Picture` reports it by Unity's rule.
7. The door hides by the inline `visibility`. An owner that sets `visibility` on the same element while it
   is hidden would have its value replaced by the saved one at the restore. No owner of the census does.
8. The door's own cost was not measured. Per frame it walks the slots (a few dozen at most) with one
   liveness check each; an owner's each-frame call is a slot lookup and a reference compare.
9. The three self-tests' own displays (see the census) are outside the door.

## The owner check

During a cutscene, open the Esc menu, go to Settings (or any sub-page), file two bug reports from there,
then Back to Home: the room map is drawn, no white box. Do the same once after minimizing the window and
restoring it, and once on the field in any room with a map. Reopening the menu should still show the map.

## Left in `.scratch/`

- `.scratch/pause-map-white/logs/`: the builds (1, 2, 3), the checks and tests (3 to 9), the runs, the
  fetch, the `check.sh` and `live.sh` scripts' outputs.
- `.scratch/pause-map-white/pictures/`: 13 before and 13 after, and the field save's 13.
- `.scratch/pause-map-white/wip/`: the patch scripts that applied the fix.
- `.scratch/xleft/`: the four player logs of the runs above.
- `.scratch/unity-EditMode.*.xml`: the results files of the EditMode runs, the first one (01:02) the
  fail-first run.
