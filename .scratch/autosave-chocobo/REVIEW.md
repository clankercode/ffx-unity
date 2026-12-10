review autosave-chocobo: land with follow-ups
0ce962f9

# Review of B217 autosave-chocobo (lane head 5c326e59; reviewed and fixed to 0ce962f9; merged ffxu-dev f91db1bf as 553688b7)

## Findings and fixes

1. **The next show flashed at full opacity for one frame** (10dd48ea, `Runtime/UI/AutosaveChocobo.cs:871`).
   - The hide branch set `_appliedAlpha = 0f`, but a hide that happens without a fade-out leaves `style.opacity`
     at 1. The next show's first frame then computed alpha≈0, compared it with the cached 0, skipped the write, and
     drew at full opacity.
   - Triggers: switching the setting to Off in the middle of a show, or an autosave window that ends while the Esc
     menu holds the tick (`!Pause.Blocking`).
   - Fix: the hide branch resets the cache to `-1f`, so the next show always writes its opacity.
   - Test: `AutosaveChocoboTests.NextShowStartsTransparentAfterAHideAtFullOpacity`.
2. **The sheet was built on the main thread at Ui start-up** (0ce962f9, `AutosaveChocobo.cs:156,172,813,912`).
   - About 81–83 ms of SDF drawing ran inside the Ui constructor, so boot time grew by that much.
   - Fix: `BuildPixels()` (worker-safe, pure `Color32[]`) runs through `Task.Run` from the constructor.
     `CreateTexture()` runs on the main thread in `EnsureSheet()` on the first Chocobo-mode visible frame.
   - Text and Off modes never create the texture.
   - If a show comes before the worker finishes, `.Result` waits for what is left. In practice the worker is done
     long before the first autosave, which comes after a room change.
   - One log line gives the timings (below).
   - Test: `SheetIsMadeOnFirstShowNotAtStartUpAndFreedOnDispose`.
3. **No mips; drawn 1.6–3.2× smaller than the sheet** (0ce962f9, `AutosaveChocobo.cs:150,172`).
   - Each frame is 160×128 but is drawn at 50×40 to 100×80, with bilinear filtering and no mips. That aliases the
     outlines at small UI scales.
   - Fix: `MipCount = 3`, `FilterMode.Trilinear`, `Apply(true, makeNoLongerReadable: true)`. The UIE shader samples
     with mips. Frame sizes are divisible by 4, so mip 2 does not bleed between frames.
   - Covered by the same test: mipmapCount, filter mode, frame sizes divisible by 4.
   - The 3440×1440 crop (100×80) is crisp, with no neighbouring-frame bleed.
4. **Dead weight** (0ce962f9).
   - `--autosave-label` and the "Chocobo + label" variant were dead weight. The lane itself chose the chocobo alone
     as the default look, and nothing in the settings could reach the label variant. Removed:
     - `CliLabel`, `LabelOverrideForTest`, `DefaultShowSavingLabel`, `ParseLabelArg`, `EffectiveShowLabel`, the label
       element and its USS rule;
     - `ActiveMode` (unused);
     - styles that were set both inline and in USS (kept in `ffxu-autosave.uss`);
     - a stray planning comment.
   - The self-test and `docs/dev-tools.md` were updated to match. `--autosave-indicator=` stays: it pins the row for
     one run and ignores unknown values.
   - Kept on purpose: about 635 lines of SDF art in `AutosaveChocoboSprite`. It is the approved original art, not
     dead code. The behaviour classes (`AutosaveIndicatorClock`, `ChocoboQuad`, `AutosaveChocobo`) total about
     240 lines.

### Checked, no change needed

- **Lifetime:**
  - The texture is created once and reused across every show (tested).
  - `Dispose` nulls the task, clears the quad texture and destroys the sheet.
  - `OpeningView.Dispose` is reached from `Ui.OnDestroy` through `_opening?.Dispose()`.
  - UI-scale, F7 and setting toggles only restyle; they never rebuild the texture.
- **When it shows:**
  - It ticks from `OpeningView` with `FlashScreens.AutosaveUntil`, inside the same `!Pause.Blocking` gate as the old
    label (`Ui.cs` ~515).
  - It sits in the SafeArea layer (5), under `Pause.Layer` (11); the live run checks this draw order.
  - It runs on real time (`realtimeSinceStartupAsDouble`), so ×2/×4 game speed doesn't affect it.
  - It hides on the next tick when the clock goes back or `AutosaveUntil` moves (EditMode tests).
- **Hidden or Off:**
  - Hidden or Off is an early return with no work.
  - `MarkDirtyRepaint` runs only when the frame index changes or the texture is set.
  - The opacity write is cached.
- **Setting:**
  - `UserSettings.AutosaveIndicator` is saved like the other fields.
  - A file without the field gets Chocobo (the default); out-of-range values clamp (`GameSettings`/`PcSettings`
    tests).
- **Scaling:** it follows `UiScale` and the safe area: 50×40 at 1280×960, 75×60 at 1920×1080, 100×80 at 3440×1440.

## Start-up cost

| | where | cost |
|---|---|---|
| before | main thread, Ui constructor | 81 ms (lane, Editor), 83 ms (EditMode test here) |
| after: pixels | worker thread | 91.4 / 94.0 / 94.7 / 98.2 / 101.2 ms (5 player runs, x-boss) |
| after: indicator constructor | main thread at start-up | 0.34–0.58 ms (one Classic run 6.65 ms, probably first-call JIT) |
| after: texture | main thread on first show | 0.53–0.85 ms |

## Checks

- `tools/unity.sh check`: compile ok at 5c326e59, at 0ce962f9 and at the merged head 553688b7.
- `tools/unity.sh test EditMode "Autosave|OpeningView|UiSelfTest|GameSettings|PcSettings"`:
  - 51/51 at 5c326e59;
  - 53/53 at 0ce962f9;
  - 53/53 at 553688b7 (5.6 s; BuildPixels 92 ms on the worker).
- Live player on x-boss, `--devsave=7`, real autosave on the 70→67 room change; every self-test step PASS. Pictures
  are in `.scratch/autosave-chocobo/review/`.
  - Remastered 1920×1080 chocobo: 75×60 px; draw order SafeArea 5 < Pause.Layer 11; frames seq 0→5 while visible.
  - Classic 1920×1080 chocobo: PASS.
  - `--autosave-indicator=text`: "Autosaving…" shows on the real autosave.
  - 3440×1440: 100×80 px, crisp; PASS.
  - 1280×960: 50×40 px; PASS.
- `tools/xleft.sh sweep 7 15 27` (x-left) after the runtime change:
  - 3/3 PASS, 3 exact map/update matches;
  - median / worst mean RGB difference 6.895 / 9.221 (lane: 6.891 / 9.258).
- Frame cost while shown was not re-measured. Only texture filtering and the creation point changed, so the lane's
  figures still stand: main −0.009 ms, render +0.047 ms, GPU +0.017 ms while shown; hidden 0 B GC, 0 redraws.

## Owner check

Load any save and walk into the next room (e.g. Besaid beach → village). When the game autosaves, a small chibi
chocobo runs in the bottom-right corner for about 3 s, fading in and out. Check this in both Remastered and Classic
(F7). It should look sharp at your resolution, and it must not appear over the Esc menu. In Settings › Interface ›
Autosave indicator, pick Text ("Autosaving…") and then Off, and check that each choice takes effect on the next
autosave and is still set after a restart.

## Follow-ups

- Optional: cache the pixels (about 0.8 MB) to a file in the user's cache folder so the 90–100 ms of worker time is
  skipped after the first boot. Start-up no longer pays for it, so this is low priority.
- Optional: the ~635 lines of SDF art could move to their own file (`AutosaveChocoboSprite.cs`) to keep the
  behaviour file short. Not done here, to keep the diff reviewable.
