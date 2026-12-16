# B453 esc-menu-shell: one window shell for the Esc menu, with global close/back, breadcrumb, key badges

Owner request, 2026-12-16 (build 208). Their marked-up screenshot is
`.scratch/owner-2026-12-16e/esc-menu-settings-mods.png` (Esc › Settings › Mods). The owner's words:

> change UI: in the esc menu, the back and resume buttons are terribly placed. The resume button could be an [X] in
> the top right, OR in the left hand column, perhaps in the same row as "FFX Unity" title but all the way on the right.
> It could also be down the bottom of that LHS section. But it should be somewhere the user expects it to mean 'this
> applies globally'. Right now, it's under whatever menu you have open which is not at all ideal.
>
> On the note of the esc menu, there's a lot of dead space on LHS that I'm sure we can do something useful with (eg
> list of top level submenus? come up with other ways to use the space too, implement the best / most useful.)
>
> Oh and I see now those buttons are actually only on the mods tab, IDK it's very poorly designed.
>   1. in top left (TL), the heading can say "FFXU > Settings" or something like that to indicate the submenu we're in.
>   2. TR: a close button (could have a [<-] button (back) on the left of the [X] close button too)
>   3. BL: a) the `[Esc] Back` thing could be a button (works to add mouse back support to any submenu using that
>      window shell), and b) the keys are all using an ugly `[xyz]` text way of showing the keys, instead of our newer
>      pretty way (which is preferred always).
>   4. BR: there is the corner of a green rectangle sticking out over the rounded corner of the border behind it.

## What is known

- The Esc menu is `Runtime/UI/PauseView.cs` (about 1470 lines). B435 added the Back / Resume bar at the end of a page,
  but in practice it only appears on the Mods pages (`ModActionsView`, `_mods.Leave`/`_mods.Resume`). B418 polished
  the menu.
- Key help is text: `KeyboardHelp` / `NavHelp` strings such as `"[Esc] Back    [↑↓] Select ..."` (PauseView.cs
  ~106-113). The same `[x]` style is also in `CharacterRenameView`, `AnywhereLoadView` and `FrameTelemetryView`.
- The good key badges are `Runtime/UI/Text/ButtonGlyphs.cs` (B361, the player's bindings and pad layout); see also
  `KeyHintRows`. B403 (key icons in game text) is a lane running now. Reuse its glyph path; don't fork it.
- The mouse back button already goes back a menu (task 83, B435 review reads it once a frame).
- The owner's rules: game menus are ours (memory "game menus ours, not Iggy"), Lua first where UI fits, short lines.

## Do

1. **One window shell** for every Esc menu page (Home, Saves, Settings and each section, Special features, Mods,
   Rename, Quit), not per page:
   - **TL:** a breadcrumb, `FFX Unity › Settings › Mods`. Each crumb is clickable and goes to that level.
   - **TR:** `←` Back (hidden at Home) and `✕` Close (= Resume) as real buttons, the same place on every page. Remove
     the per-page Back / Resume bar (B435) once these cover it, and keep Down-past-the-last-row keyboard reach some
     other way, or drop it if TR is reachable.
   - **BL:** the key help as key badges from `ButtonGlyphs` (keyboard or pad, following the last input). Each badge is
     clickable where it means an action (Back, Close).
   - **BR:** fix the green rectangle poking over the rounded corner. Find the class of the fault (a child not clipped
     to the panel's radius) and fix it in the shell.
2. **The left column's dead space:** the owner asks for ideas and wants the best ones built. Suggested by the owner:
   the top-level submenus, always visible, so you can jump between Saves / Settings / Mods without going Home. Pick
   what earns its place (for example the top-level list, plus a small status block: play time, location, the current
   save or quick-save slot). Say what you chose and why in the report, with pictures of the options you dropped.
3. **Fix the class:** move every `[x]`-text key help in FFXU's own windows to the badge row (`CharacterRenameView`,
   `AnywhereLoadView`, `FrameTelemetryView` and the rest you find; census them with grep). The dev panels may keep text
   if badges don't fit, but say so.
4. Mouse, keyboard and pad all work: Esc and pad East go back, Start closes, the mouse back button goes back, and
   clicks on the TR buttons and crumbs work.
5. UI scale 100% and 150%, 16:9, 21:9 and 4:3, Classic and Remastered.

## Checks

- `tools/unity.sh check`.
- `tools/unity.sh test EditMode "PauseView|PauseMenu|ModActions|Settings|KeyHint|ButtonGlyph|UiOrderTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|TextCoreTestFonts"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/esc-menu-shell` on developer saves: pictures of every page at 16:9,
  plus Mods at 150% and at 4:3, before and after. Cost line: menu open cold/warm (B123's `pc-menu-bench`) must not get
  worse.
- A gallery of before/after pictures for the owner, linked from `galleries.html`.

Runner: Opus high (UI with pictures). Review: Opus or glm54 medium plus the lead's picture check.
