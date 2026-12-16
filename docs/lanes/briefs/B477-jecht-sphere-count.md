# B477 jecht-sphere-count: the Jecht Spheres mod shows how many spheres are collected, everywhere

Owner request, 2026-12-16 19:3x: "does jecht sphere helper show how many spheres we've collected? if not, we should add
that as a feature of it somewhere."

## What is known

- The bundled mod `unity/FFXUnity/Assets/StreamingAssets/mods/jecht-spheres/` (API 37, B436 jecht-sphere-map
  cae7305b3) only marks spheres on the minimap and room map. The count appears **only** as each marker's label
  ("Jecht Sphere n/9") and only in a room that has a sphere: nowhere else shows how many are collected.
- `ffxu.jecht_spheres.progress()` returns `taken, total, mask` from the save alone (it works in any room, docs/modding.md
  ~line 1878). The S.S. Winno sphere has no flag, so total is 9 placed spheres (say so where the count shows).
- Mod UI already available: `ffxu.ui.window` (anchors, `show`, `collapsible`, `avoid_hud`; docs/modding.md "Windows"),
  `ffxu.ui.toast`, `ffxu.ui.settings`, and `ffxu.menu` actions in Esc › Mods. Other bundled mods to copy from:
  `primer-helper` (B399) and `airship-helper` show progress windows and toasts.
- Lua first (docs/lanes/RULES.md): this is mod-side work. Only grow the API if something is really missing.

## Do

1. Show the count `Jecht Spheres: n/9` somewhere the player can see it at any time without being in a sphere room.
   Suggested: a small collapsible window (show "field", off by default or folded, a Settings › Mods row to show it),
   plus a line in an Esc › Mods action ("Jecht Spheres: n/9 found", listing which areas still have one if the
   per-sphere room is known from the native data). Pick the least intrusive design that is always reachable, and say
   why in the report.
2. A toast when a sphere is taken: "Jecht Sphere n/9".
3. Read the count only when it can change (room load, the existing 16-update watch while a sphere is open, a setting
   change); no per-update work in rooms without spheres (keep the mod's event-driven rule).
4. Update the mod's header comment, `mod.toml` description and `docs/modding.md` (the bundled mod's paragraph).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "ModdingApi37|JechtSphere|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- A test that fails first (the mod's Lua run against a stubbed `ffxu.jecht_spheres.progress`, as other bundled-mod
  tests do), covering the count text and the toast on a change.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/jecht-sphere-count`, developer saves only: one picture of where the
  count shows on a field save, both looks (F7). `--map-jump=235,0` reaches a sphere room (B436 note).

## Not this lane

- B400 completionist mod (it may reuse this count later).
