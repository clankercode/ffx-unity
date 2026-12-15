# B450 exe-icon: our own application icon for Windows, Linux and macOS, set in Unity

Owner request 2026-12-16 (in chat): "exe icon (windows and linux; and ideally configured through unity so it'll work
for macos too if built for that)."

Runners (owner's pick):
- **Icon art:** an Opus subagent at xhigh. Its scope is only the icon creation. It writes the art into
  `.scratch/exe-icon/art/` and commits nothing.
- **Everything else:** a glm-5.3-flash lane: Unity settings, tests, builds and checks. It commits the art too.

## What is known

- No icon is set. `ProjectSettings/ProjectSettings.asset` has `m_BuildTargetIcons: []`, so every build shows
  Unity's default icon.
- Builds go through `Assets/FFXU/Editor/BuildChecks.cs` (`BuildLinux64`, `BuildWindows64`, both from
  `Assets/Scenes/Boot.unity`). `tools/release.sh` copies the whole `linux64/` player folder into a progress build.
- Unity takes the **default icon** (Player Settings › Icon, `PlayerSettings.SetIcons(NamedBuildTarget.Unknown, ...)`)
  and makes each platform's icon from it:
  - Windows: embedded in `FFXUnity.exe`;
  - macOS: the `.app`'s icns;
  - Linux: `FFXUnity_Data/Resources/UnityPlayer.png`, which the player uses for its window and taskbar icon.

  The lane checks each of these rather than trusting this list.
- Tools here: `rsvg-convert`, ImageMagick (`magick`).

## The art (Opus xhigh, art only)

- **Original art only.** It is committed to git and goes public through the public repo:
  - no Square Enix logos or the Final Fantasy X logo or its lettering;
  - no game characters, symbols (the Yevon emblem, Sin, a summon, a sphere-grid copy) or extracted game art;
  - no traced or "inspired-by" copies of any of these.
- It should read as this project (**FFXU**, a fan port in Unity) and still read at 16×16 and 32×32.
- The source is an **SVG** written by hand or by script, plus PNG renders made from it with `rsvg-convert`:
  - `ffxu-icon.svg`;
  - `ffxu-icon-1024.png`;
  - 512, 256, 128, 64, 48, 32 and 16 px PNGs;
  - optionally hand-tuned 16 and 32 px SVGs if the big design muddies when small.
- Square, with a transparent background, and it must work on both light and dark taskbars.
- Make 3-4 directions first. Make a contact sheet of them at 256/48/32/16 px on light and dark grounds, and look at
  it. Pick one and polish it. Keep the sheet as `.scratch/exe-icon/art/directions.png` so the owner can see the
  others.
- Finish with `.scratch/exe-icon/art/ART-READY.md`: the chosen direction, why, the file list, and the
  contact-sheet paths.

## Do (glm-5.3-flash lane)

1. **Wire the icon in Unity.**
   - Import the art at `Assets/FFXU/Branding/FFXUIcon.png` (1024 px), plus the SVG source beside it outside
     `Assets/`, e.g. `unity/FFXUnity/Branding/ffxu-icon.svg`.
   - Set it as the project's default icon, so a build from the Editor GUI for any platform, macOS included, gets it.
   - Commit only the icon lines of `ProjectSettings.asset`. Restore any other re-saved settings.
   - Add a per-platform Standalone entry only if Unity needs one for small sizes.
2. **Make it fail-safe.** Add an EditMode test `AppIcon` that fails before the change. It checks that:
   - the default icon is set and points at `FFXUIcon.png`;
   - the texture is at least 256 px;
   - its importer settings keep it sharp: no compression artefacts, mipmaps as Unity needs.
3. **Check each platform:**
   - **Linux:** build linux64. `FFXUnity_Data/Resources/UnityPlayer.png` must be our icon (compare it to the art).
     Run the player windowed on x-left via `tools/xleft.sh` and confirm the window icon (`xprop _NET_WM_ICON` or a
     taskbar still). Developer saves only.
   - **Windows:** build win64 once (`nice -n 15`). Show that `FFXUnity.exe` carries our icon: extract the
     `RT_GROUP_ICON`/`RT_ICON` resources with a small stdlib Python PE reader, or `7z`, and compare them to the art.
   - **macOS:** no build support here. Show that the setting is the platform-neutral default, which macOS builds
     read, and note it in the report.
4. **Desktop entry (Linux):** add `ffxu.desktop` and `ffxu.png` (256 px) beside the player in `linux64/` from
   `BuildChecks.BuildLinux64`, so a launcher or file manager can show the icon. Keep the `.desktop` file's `Exec`
   relative (via `%k`) or document how to install it; don't hard-code a user path. Leave the progress-build `ffx.sh`
   alone.
5. **Docs:** one short section in `docs/dev-tools.md` (or the build doc): where the icon lives and how to re-render
   it from the SVG.

## Checks

- `tools/unity.sh check`.
- `tools/unity.sh test EditMode "AppIcon|BuildChecks|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- One linux64 build and one win64 build, with the checks above. Run them one at a time under `nice -n 15`.
- `python3 -I tools/check-privacy.py` passes with the PNG and SVG added.

## Not this lane

- In-game logos, the title screen and splash screens.
- A Windows installer or Start-menu shortcut.
