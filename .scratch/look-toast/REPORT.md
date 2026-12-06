ready 49bf23cb

# Lane B86 `look-toast` report

## What changed

- **`unity/FFXUnity/Assets/FFXU/Runtime/UI/LookToast.cs`** (new): F7 look status toast showing an `F7` key badge and constant text (`Look: Remastered`, `Look: Classic`, or `Look: Classic/Remastered (set by the command line)` when pinned by `--look=`) for 2.0 s wall time (`Time.realtimeSinceStartupAsDouble`). Uses a single box translated on/off screen via `UsageHints.DynamicTransform | UsageHints.DynamicColor` so a second press replaces the text and resets the timer in place (no stack) with zero per-frame managed allocation.
- **`unity/FFXUnity/Assets/FFXU/Runtime/Look/LiveLook/LiveLook.cs`**: `LiveLookDriver.ToggleFromKey()` toggles via `LiveLook.Toggle("F7")` and calls `Ui.Instance?.ShowLookToast(LiveLook.Classic, LiveLook.Pinned)`. The Settings › Graphics › Look row calls `LiveLook.Toggle("Settings")` directly and does not raise the toast because the row itself shows the look.
- **`unity/FFXUnity/Assets/FFXU/Runtime/UI/Ui.cs`** and **`Resources/ffxu.uss`**: Mounted `LookToast` in `_noticeLayer` (`save-notice-safe`), ticked before early returns in `Ui.LateUpdate()`, and passed `_noticeLayer` to `KeepMenuAbove` so notices remain above the Esc menu and Saves page without rebuilding render data.
- **`unity/FFXUnity/Assets/FFXU/Tests/EditMode/LiveLookTests.cs`**, **`LiveLookSelfTest.cs`**, **`Runtime/Look/README.md`**: Added 3 EditMode tests (Classic/Remastered/pinned text, replacement and 2 s expiry, zero steady-state allocation), `--live-look-toast` self-test mode, and README note.

## Placement

Top centre of the UI safe area (`top: 28px`, height `36px`, `y = 28..64`), over `MovieView` (`sortingOrder 5`), `SkipFmvButton` (`7`), world, menus, title, and Esc menu (`top: 12% = 86px` at 720p). Clear of the FPS counter (`x = 8..115, y = 8..40`), save notice (`top: 72px`, right), battle command window (bottom left), and CTB bar (right) at both 16:9 (`1280x720`) and 4:3 (`1024x768`).

## Checks

- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test`: **1416 passed, 0 failed, 7 skipped** (1423 total; all 3 new `LookToast` tests passed).
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Live pictures (`x-boss` hidden Vulkan; also verified battle `8,0,4` on `x-left` windowed, exit 0):
  - Field 16:9 (`--devsave=7`): `.scratch/look-toast/field-1280x720-classic.png`, `.scratch/look-toast/field-1280x720-remastered.png`, `.scratch/look-toast/field-1280x720-pinned-classic.png`
  - Field 4:3 (`--devsave=7`): `.scratch/look-toast/field-1024x768-classic.png`, `.scratch/look-toast/field-1024x768-remastered.png`
  - Battle `8,0,4` (`--devsave=7 --battle=8,0,4`): `.scratch/look-toast/battle-1280x720-classic.png`, `.scratch/look-toast/battle-1280x720-remastered.png`, `.scratch/look-toast/battle-1024x768-classic.png`, `.scratch/look-toast/battle-1024x768-remastered.png`
  - Battle with command window open (`--devsave=7 --battle=8,0,0`): `.scratch/look-toast/battle-cmd-1280x720-classic.png`, `.scratch/look-toast/battle-cmd-1280x720-remastered.png`, `.scratch/look-toast/battle-cmd-1024x768-classic.png`, `.scratch/look-toast/battle-cmd-1024x768-remastered.png`
  - Menus (`--live-look-awkward`): `.scratch/look-toast/awkward-esc-classic.png`, `.scratch/look-toast/awkward-esc-remastered.png`, `.scratch/look-toast/awkward-fieldmenu-classic.png`, `.scratch/look-toast/awkward-fieldmenu-remastered.png`

## Leftovers & known issues

- Box run folders cleaned on `x-left` and `x-boss` (`clean --all`); local `.build/player` and temporary Unity/xleft logs deleted. Only `PROMPT.md`, `REPORT.md`, and the cited PNGs remain in `.scratch/look-toast/`.
- Known issues: none.
