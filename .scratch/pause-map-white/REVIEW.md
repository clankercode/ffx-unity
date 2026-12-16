land with follow-ups (head f0cc1f079)

Review B471 pause-map-white (glm-5.4, high, review-and-fix), 2026-12-17.
Lane head b5414291c, with ffxu-dev merged first (the lane's own merge, 7b23f7ede, at 701c22bff): no conflict,
and ffxu-dev had touched none of the lane's files. Five review commits follow, a8c63e020 to ccb8adbb9. The
live self-test first ran at 3a4a24702; ccb8adbb9 only removes two lines that do nothing (fix E).
ffxu-dev moved on while the review ran, so it was merged again at the end: f0cc1f079, the head, with ffxu-dev
at a6276f935 (73 commits). No conflict. Three files were changed on both sides and merge by themselves
(`docs/dev-tools.md`, `ModHudView.cs`, `PartyPickerView.cs`: 8 lines of the lane's), and ffxu-dev touched
none of the lane's other files, nor the still's maker (`MapRenderer`) or the bug report. At the head the
compile check, the EditMode filter and the live self-test ran again (below). ffxu-dev was 9 commits further
on as this was written (cfb459d24: the bridge-shadow lane; none of its 16 files is one of this lane's).

## Findings

1. **The cause is right, and both candidate callers are closed or healed.**
   - The room map keeps one still and frees it whenever anything asks for the same picture at another pixel size
     (`MapRenderer.Ensure`). The Esc menu stood on a sub-page, something asked, Home's `Image` kept the freed
     still, and Back on Home found its box the size it had drawn for, so nothing asked again. An `Image` keeps
     the mesh it made while its texture was live (read in Unity's IL: its `OnGenerateVisualContent` returns
     at once when its source reads as null, and a destroyed texture does), so it is never made to draw
     again. That old mesh is white on the owner's machine and on x-boss: before any fix the box's mean
     colour was 0.996 at 8 of the 13 pictures of the lane's live run.
   - Candidate 1, a bug report asking while the rail reports no size (it fell back to 640x360): closed.
     `BugReports.MapPicture` asks for `MapView.KeptStillSize` first, and for a size only when there is none.
   - Candidate 2, the still remade by `MapView.KeepStill` after the window was minimised: healed, not closed.
     `KeepStill` can still remake the still while the menu is open (a window or scale change). The rail keeps
     its picture through the door now, its own tick asks for the map again when the one it shows is not live,
     and the frame's tick hides a dead picture in the frame it finds it. One extra draw each time.
   - Which caller it was in the owner's log is not known (no size is logged): lane follow-up 1.
   - What else can put a freed texture on a UI element: nothing found. Every `.image =` and
     `style.backgroundImage =` write in `Runtime` was listed again at the head (29 sites in 12 files), and
     every file that writes its own mesh (17 besides the door). Every RenderTexture-fed picture goes through
     the door. The 29 writes split into 3 that are the door's own put callbacks (LoadingView, PcMenuBackdrop,
     SetupFlow), 1 owner's own clearing write beside its door call (LoadingView), 8 self-test displays
     (`MovieFrameGenSelfTest` 4, `F11MovieFillSelfTest` 3, `Spoils3DSelfTest` 1) and 17 plain `Texture2D`
     sites: save pictures, article diagrams, message textures, mod icons, the save notice, one sea still.
     Those are outside the brief's class and were there before: each place that frees such a picture assigns
     the next one or null in the same call as the free (by Unity's rule `Destroy` takes effect at the end
     of that update, so the null is a real change there), or takes the element off (the mod windows and
     the mod HUD leave the hierarchy before their icon caches are destroyed). One corner of that was not
     chased: follow-up 13. The project has no uGUI (no `RawImage`, no `Image.sprite`).
   - Read in Unity's own IL: in 6000.3 `Image.image = null` does nothing once the texture the element held
     is destroyed (the setter returns when the new value reads equal to the element's picture). So clearing
     the picture cannot undo a loss. Hiding the element, which the door does, is what keeps a dead picture
     off the screen. Lane follow-up 6 is so.

2. **The door (`LivePicture`): the rule is the one asked for.**
   - Retry rule: a texture that is not live (destroyed, or a RenderTexture without its resource) is never put
     on. The picture is hidden at once (inline `visibility: Hidden`, the owner's own value kept) and asked
     again every 0.5 s, at most 12 times. The first ask is immediate.
   - Clock: `Time.realtimeSinceStartupAsDouble`, unscaled, in the door and in the rail's own tick: the same
     paused and at x1 and x4. Minimised, no frame is rendered, so the frame's tick (`onBeforeRender`) does
     not run: nothing is looked at there and no try is used. With the Esc menu up the game is paused, and
     B81 measured 0 updates while minimised with a pause held, so the rail's own tick should not run
     either. On restore the rail's tick calls `Check` first thing and the frame's tick runs before the
     first render, so no dead picture is drawn on restore. (Read from the code and B81's notes; the
     minimise path was not exercised live: lane follow-up 2.)
   - After the 12th ask: no owner in the game passes a `redraw`, so a door slot simply stays hidden until its
     owner brings a live texture, or its maker makes the same one live again (it is shown again unasked, and
     since fa0d745aa with its dozen asks anew). The rail has its own clock and its own ending: after its dozen
     it sets `_asksDone` and takes its frame off whole (`display: None`); the next open, a resize or a fog
     revision starts it anew. Two endings for one rule: lane follow-up 5.
   - GC: nothing on the frame's path. `AnOwnersEachFrameCallWithTheSamePictureAllocatesNothing` runs 100
     rounds of `Show`, `Watch`, `Check` and `Tick` with nothing changed: 0 allocations. On the lane's door it
     was 100, one closure object for each `Show(Image, ...)` (fix A). The slot's attach callback is made once
     per slot; no lambda is made in a tick.
   - Leaks: a slot (the element, and a plain reference to the owner's texture) is kept until its owner's
     `Unbind` (`PcMenuBackdrop`), the UI's `Clear` at the panel's end, or, for owners that never say, until
     the list is at its cap (64) and the slot's element is in no panel: then it is let go, and the owner says
     again when it shows the element next. The texture's memory stays its maker's to free, and the makers
     still do. A room change closes the Esc menu with the rest of the panel; nothing in the door is keyed by
     room. A mod reload: the mod HUD's glass only asks `Live` where it writes its mesh (no slot); mod icons
     are `Texture2D`, outside the door.
   - One defect that was in play (fix A), two that were latent (fixes B and C).

3. **The callers (13 files, 37 call sites): the same behaviour when the texture is live.**
   - `Show` with the same live texture returns at once on the slot's `KnownLive` flag, without a native call:
     the element is touched only when its texture changes, as before the door.
   - A new live texture is put on in the owner's own call, the same frame, before the render. So there is no
     hidden frame for the movie's pictures, the PC menu backdrop, the loading art or the aeon previews.
   - The mesh elements (the room map's own picture, battle portraits, the spoils stage, the party picker,
     the mod HUD's glass) check `Live` where they write the mesh, so a dead texture gets into no mesh either.
   - A caller that was missed: none found (the census in finding 1).

4. **A bug report's own map is correct.** A report asks for the still's kept size, so it gets back the still
   the Home page shows, and its screenshot's map is that same picture. In all four live runs each of the three
   reports asked for 232x140 and "the rail's picture holds live".

5. **The tests: the lane's fail-first holds.**
   - At 9042e5dfb (the tests as the lane wrote them, the fix not in yet): 7 tests, 3 failed, exit 8, the same
     three the lane names. `.scratch/unity-EditMode.BZS38dnJ.xml`.
   - The three tests of this review, each on the lane's door before its fix: 19 of 22 passed, those 3 failed.
     `.scratch/unity-EditMode.c6vjOR4a.xml`.
   - The self-test's own time limit was wrong (fix D).

6. **Cost: measured, with temporary EditMode tests that are not committed.**
   - A frame with nothing changed (two owner calls, the rail's `Check`, the frame's `Tick`), best of 5 x
     200000 frames: 2 slots 0.061 us, 8 slots 0.104 us, 64 slots (the cap) 0.445 us.
   - Each RenderTexture slot makes one native `RenderTexture.IsCreated()` a frame, in the tick: 7 ns a call
     (measured in the editor's batch, without a graphics device, on a never-created one, so a floor).
   - The slot lookup is a linear scan, so the cap is what keeps it flat. A few slots exist at once in play
     (the Esc menu one, a movie a few), which is under 0.2 us a frame of main-thread work, about 0.001 % of
     a 16.7 ms frame. Not counted in play.

## Fixes

- A. a8c63e020: `Show(Image, ...)` made its closure object at every call (the compiler makes a closure's
  object where its enclosing method starts): 24 bytes once per frame of a movie's picture and of each aeon
  preview shown, against the door's own "nothing is allocated on the frame's path". In play. The lambda moved
  to a method of its own, never inlined, called when an element's slot is made. Checked in the compiled IL
  with Unity's own compiler: `Show(Image, ...)` makes no object now. Fail-first: 100 allocations over 100
  rounds.
- B. fa0d745aa: a picture whose dozen asks had run out kept that count when its texture was made live again
  and then went once more: it was never asked for again. Latent (no owner passes a `redraw`). The count
  starts anew each time a picture is put on, the half-second pace kept. Fail-first: 12 asks where 13 were
  due.
- C. 4ff75c8a9: `Clear()` dropped the slots and left the door's inline `Hidden` on any element it had hidden,
  with nobody left to show it again. Latent (it runs once, at the UI panel's end). It now lets each slot go
  the way `Unbind` does. Fail-first: the element was still hidden after `Clear`.
- D. 3a4a24702: `PauseMapSelfTest.Watch` held the limit against the player's clock, so the run had that much
  less than the limit (start-up and load came off it). Now counted from the watch's start, as the other
  self-tests do. No EditMode test: a self-test's own coroutine, one line.
- E. ccb8adbb9: two lines that did nothing. The Image's put wrote `StyleKeyword.None` to a background
  picture that an `Image` never reads (Unity's `Image` class does not name it, read in its IL), and
  `AskAgain` hid its slot twice in one call. Nothing new is drawn, so the live runs stand from 3a4a24702.

## Test counts

The EditMode filter is the brief's, then `LivePictureTests|PauseMapWhiteTests`:

```
Pause|EscMenu|Map|Minimap|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|
UiOrderTests|SafeScroll|LivePictureTests|PauseMapWhiteTests
```

- Lane fail-first, 9042e5dfb: `PauseMapWhiteTests` 4 of 7 passed, 3 failed, exit 8 (compiled).
- 3a4a24702 (the live runs' commit): `tools/unity.sh check` gives `FFXU compile ok`; the filter gives 472 of
  475 passed, 0 failed, 3 skipped (`.scratch/unity-EditMode.cJzkL3r6.xml`).
- ccb8adbb9: the same two give `FFXU compile ok` and 472 of 475 passed, 0 failed, 3 skipped
  (`.scratch/unity-EditMode.HetE2AqL.xml`). `LivePictureTests` 22 of 22, `PauseMapWhiteTests` 7 of 7.
- f0cc1f079 (the head, ffxu-dev merged again): the same two give `FFXU compile ok` and 474 of 477 passed,
  0 failed, 3 skipped (`.scratch/unity-EditMode.GGRUQjAW.xml`). `LivePictureTests` 22 of 22,
  `PauseMapWhiteTests` 7 of 7. The two more tests came with the merge.
- The 3 skipped are the known ones: two `ModelDetailCensusTests` (need `FFXU_HD_CENSUS_DIR`) and one
  `RigMapTests` (needs `FFXU_RIG_CENSUS_DIR`).
- Each log has Unity's compile line and no `error CS`. One Unity job at a time, under `nice -n 15`.

## Live, at 3a4a24702

`tools/unity.sh build linux64` gives `FFXU build linux64: Succeeded (0 errors)`. Then on x-boss, hidden,
GLCore, in the review's own folder `/data/shared/ffxu-runs/review-pause-map-white` (developer saves only),
cleaned after: `Removed /data/shared/ffxu-runs/review-pause-map-white (435M)`.

- save 22 (a cutscene, map 267), stamp 20261217-030317-1752715, exit 0:

  ```
  ffx selftest: PASS (pause map: 13 pictures, the rail's picture live at each, no box white (the brightest mean 0.212, white is 0.706))
  ```

- save 7 (the field, map 70), stamp 20261217-030404-1776226, exit 0:

  ```
  ffx selftest: PASS (pause map: 13 pictures, the rail's picture live at each, no box white (the brightest mean 0.247, white is 0.706))
  ```

- `log-scan`: 0 exception/error lines in each log.
- 11 of the 13 pictures in each run have a measured box: 0.189 to 0.212 (save 22), 0.245 to 0.247 (save 7).
  The two taken while the Options page is up have the rail off-panel, so no box is measured there.
- The owner's case, now (`05`, save 22): `the rail's picture live, 232x140; the rail asks for 232x140, the
  room map's own still is 232x140; ... the box's mean colour 0.189 (rows from the top), 0.211 (from the
  bottom)`.

## Live, at the head f0cc1f079

The same build and the same two runs again, once ffxu-dev was merged in: `FFXU build linux64: Succeeded
(0 errors)`, and the review's folder on the box is gone again:
`Removed /data/shared/ffxu-runs/review-pause-map-white (434M)`.

- save 22, stamp 20261217-034911-3688415, exit 0:

  ```
  ffx selftest: PASS (pause map: 13 pictures, the rail's picture live at each, no box white (the brightest mean 0.212, white is 0.706))
  ```

- save 7, stamp 20261217-034954-3711131, exit 0:

  ```
  ffx selftest: PASS (pause map: 13 pictures, the rail's picture live at each, no box white (the brightest mean 0.246, white is 0.706))
  ```

- `log-scan`: 0 exception/error lines in each log. 11 pictures measured in each run: 0.189 each (save 22),
  0.244 to 0.246 (save 7). Each of the three reports in each run: "the rail asks for 232x140, the room map's
  own still is 232x140, the rail's picture holds live, 232x140".
- No pictures were fetched from these two runs: the 13 for the lead are from 3a4a24702, with the same box means.

## Follow-ups

The lane's nine stand (`REPORT.md`). None is on a player's path today:

1. A log line at `MapRenderer.Ensure` (old size, new size, caller), to name the caller next time.
2. The window-minimise path was not exercised live.
3. A room change and a look switch while the menu is open were not exercised live.
4. `MapView.KeepStill` can still remake the still while the menu is open; the door heals it at one draw.
5. After the dozen asks the rail hides its frame whole and the door hides only the picture: two endings.
6. `Image.image` hands back a destroyed texture; `PauseInfoView.Picture` reports it by Unity's rule.
7. The door hides by the inline `visibility`. An owner writing `visibility` on the same element while it is
   hidden would have its value replaced at the restore. No owner of the census does.
8. The door's cost: measured now (finding 6).
9. The three self-tests' own displays are outside the door.

From this review:

10. `PauseMapWhiteTests.Rail` (line 179): the comment "(after the fix the picture's own keeper asks too)" is
    stale. The door never asks for the rail; the rail asks by its own clock. A comment in a test, left.
11. Two of the self-test's 13 pictures (the Options page) have the rail off-panel and measure nothing, and
    the PASS line's count includes them. Fine as a check of the Home page; worth knowing when reading it.
12. `IndexOf` is a linear scan over at most 64 slots: fine at 0.45 us a frame. A lookup by element would be
    the next step if the cap were ever raised.
13. The door is for RenderTexture-fed pictures, as the brief asks. The plain `Texture2D` pictures (save
    pictures, mod icons, the save notice) rest on each owner clearing its element in the same call as the
    free, and all do today. One corner was not chased: `ModWindows.Picture` frees a picture file's old
    texture when the file was edited, for every window that shows it, while only the window being rebuilt
    is handed the new one. Seen by reading; never seen live. The door would cover it as it is (`Live` is
    false for a destroyed `Texture2D` too), at a slot per element.

## Owner check (to paste)

B471 pause-map-white: the Esc menu's map preview never shows a white box. During a cutscene, open the Esc
menu, go to Settings (or any sub-page), file two bug reports from there, then Back to Home: the room map is
drawn where it was, no white box. Do the same once after minimising the window and restoring it while the
menu is open, and once on the field in any room with a map. Close and reopen the menu: the map is still
there. File a bug report from Home: the map in its own screenshot is the map the page shows. Watch a movie
and open the Aeons page: the pictures draw as before, with no flash of an empty picture at the start. If a
map ever fails to come back, its frame is empty (no picture), never white: that is the designed end after
about 6 s of asking.

## For the lead

- Pictures of my first live run (3a4a24702; the head's run drew the same box means), never read here:
  `.scratch/pause-map-white/review/pictures/save-22/` (13 PNGs).
  Each should show the Esc menu of the cutscene save with its left rail on the Home page and the room map in
  its frame (a dark map; box mean 0.19 to 0.21). `02` and `03` are the Options page after a report, where
  the rail is off-panel. `05` is the owner's case: Back from Settings after the still was remade.
- Evidence: `.scratch/pause-map-white/review/logs/` (`run.result`, `live.result`, `recheck.result`,
  `postmerge.result`, `postlive.result`, the Unity logs, `cost.txt`); the player logs
  `.scratch/xleft/20261217-030317-1752715.log` and `20261217-030404-1776226.log` (3a4a24702) and the two of
  the head's run (stamps in `postlive.result`); `.scratch/unity-EditMode.{BZS38dnJ,c6vjOR4a,cJzkL3r6,HetE2AqL,
  GGRUQjAW}.xml`.
- The Unity build rewrote three tracked settings assets in the worktree (`Settings/DefaultVolumeProfile.asset`,
  `PC_RPAsset.asset`, `UniversalRenderPipelineGlobalSettings.asset`). They were restored with
  `git checkout --`; nothing of them is committed.
- A stray folder in the main tree, by my error: `/data/projects/ffx-unity/.scratch/pause-map-white/review/alloc/`
  (`UIE.dll`, `UIE.il`: copies of Unity's UIElements assembly and its disassembly, made to read the IL;
  gitignored scratch). My remove was refused by a safety check on `rmdir`, and I did not work around it.
  Please remove it.
