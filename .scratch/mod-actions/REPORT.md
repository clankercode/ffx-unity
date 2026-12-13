ready 2298d7fe4

# B290 mod-actions

## Design
- **Mod API 12**: `ffxu.menu.action/remove`. A Mods page (Esc › Mods, F10 › Settings › Mods) lists mods, then
  actions; keys, mouse, pad; a filter box (Tab / Y) above 12 actions.
- **`ffxu.cheats.grant_ap`**: a native frame-boundary job paying AP per level step via `MsSaveAddAP`, as battle
  results do. Refused in battle, menus, sphere grid, room changes. Needs `cheats = true` + "Allow cheat mods" (off).
- Bundled `grant-ap` mod (off): 100, 1,000 or next-S.Lv AP, per member or party.
- Merged ffxu-dev (B291): CurrentApi 13; both API sections, gates and abi modules kept.

## Commits and tests
- e0010df3f native (9 tests); 31dd28076 C# + docs; 81c63e373/528afeb03 live self-test.
- 1bad3c718, 6aced316a, 3c2488f25, 363938235: the filter box takes keys only when asked. A **shared helper
  `FfxuKeys.FocusOnDemand`/`FocusField`**: the box can't take focus until asked; navigation and Tab stop at it.
  Focus is taken a frame after Tab, held 3 frames. Same class as B135; no other screen touched.
- Clippy clean; native 700/0 after the merge. EditMode `Mod|Pause|OptionsPanel|ModActions` 1400/0 fail;
  `ModActions|Modding|Pause` 216/216; after the merge `Modding|ModWindowFrame|NativeExports|PauseMenu|ModActions|Pause`
  226/226.
- Mutations: uncapped native step → 2/9 fail; gate ignoring the setting → the refusal test fails; no navigation
  stop → live Tab step fails.

## Live (x-left, devsave 95, 31 throwaway mods / 324 actions)
- Run 7 (363938235) PASS with the window focused. Runs 3-5 failed on Tab; one passed falsely unfocused (now logged).
- Esc and F10 open it; 25 D-pad downs scroll; Esc/East leave the filter, not the page. Filter 0.90 ms.
- Refusal names the setting. Tidus S.Lv 0 → 1 (+6,205 AP); Status agrees.
- Menu closed, mods off/on/off/on: mods 0.010/0.012/0.011/0.011 ms, mainWork 3.06/3.01/2.98/3.01 ms, GPU 3.59
  flat, GC ≤208 B both ways. **It costs nothing.**
- Merge head 2298d7fe4 (native rebuilt): live run 8 PASS again, focused, 0 log errors; mods 0.012/0.014/0.012/0.013 ms.
- Pictures looked at: `.scratch/mod-actions/pics/` (filter, refused, granted, Status).

## Sweep 7 15 27
2298d7fe4: 3/3 PASS, exact map/update matches, worst 9.18/255.

## Owner check
Turn on "Grant AP" and "Allow cheat mods" (Settings › Mods); Esc › Mods › Grant AP › "Tidus: AP for the next S.Lv":
the new S.Lv shows and Status matches. With cheats off it is refused. Esc in the filter leaves the filter first.

## Leftovers
Both boxes cleaned. Kept: .scratch/mod-actions/logs/ and pics/; temp files removed.
