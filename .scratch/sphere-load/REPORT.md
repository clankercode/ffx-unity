ready 0cccb1142

# B254 sphere-load: report

Owner report: "loading from a save i made at a sphere just now (save 242) put me back at the start of the level" (Thunder Plains North, map 162).

## Finding: what the original game does

In the original game, a sphere save loads at the sphere. Every save-sphere script calls native 0x016f `BackupEventJump(entrance)` (0x0085c430). That call sets the record's return point to the sphere's own entrance (+0xb8) and to the current map (+0xba). The game's writer (TkMenuPreSave) packs the live record unchanged. Loading runs `MapJump(-1, 0)`, which jumps to +0xba/+0xb8, so the party lands at the sphere. The return point moves back to the entry entrance only on the next map entry, when TkInitScene's autosave runs.

Census: native 0x016f is called at 634 sites in 104 event scripts (`.scratch/sphere-load/scan/out.txt`). The sphere entrance differs per room, for example kami03 = 3, kami00 = 3, map 82 = 7. So no single fixed number would work, and the fix has to keep whatever value the script wrote.

## Cause

FFXU's `pack_at_boundary` (`native/ffx-unity-core/src/abi/saves.rs`) is shared by quick save, F12 Save now and the owned sphere save screen. It always overwrote +0xb8/+0xba with the entrance the party came in by (+0xc) and the current map. That erased the return point the sphere script had just set, so every save made at a sphere in FFXU loaded at the room's entrance.

The owner's `ffx_246` is an autosave written after loading the broken save 242. It already carries entrance 2.

## Changes

| File:line | Change |
|---|---|
| `native/ffx-unity-core/src/abi/saves.rs:255-279` | New rule `return_point(record)`: if +0xba already names this map, keep +0xb8/+0xba (a sphere set them). Otherwise use the entrance the party came in by, as before. |
| `saves.rs:302` | `pack_at_boundary` writes `return_point(&copy)` instead of the fixed overwrite. |
| `saves.rs:622-640` | Unit tests `return_point_keeps_a_sphere_entrance_on_this_map` and `return_point_drops_a_point_left_by_another_map`. |
| `native/ffx-unity-core/src/abi/core/tests.rs:449-505` | Besaid devsave live test: calls the game's real 0x0085c430 with a different entrance, packs, asserts the file's 0xf8 equals the sphere's entrance and the map is unchanged, then restores. |
| `unity/.../SelfTests/SphereLoadTest.cs` (new, 330 lines) | `--selftest-sphere-load --devsave=N --start-entrance=S`: enters by another door, walks to the sphere, saves through the owned save screen, then loads from the Esc menu and from the title. Each load must land at the sphere's entrance, with the leader within 6 units of where they stood at the sphere. |
| `docs/dev-tools.md:682-692` | Flag documented. |

Behaviour kept as in the game: a quick save made in the field after walking away from a sphere (without changing room) also loads at the sphere, until the next map entry.

## Tests, and how each fails when the rule is broken

With the rule broken (`if false && ...`, saved in `saves.rs.fixed`, then restored):

- The unit test fails with `left (2,162) right (3,162)` (`native-unit-broken.log`).
- The Besaid live test fails with "a sphere save must load at the sphere's entrance", left 2, right 0 (`native-besaid-broken.log`).
- The self-test fails when 0xf8 differs from the sphere's entrance, or when the loaded entrance or leader distance is wrong.

## Checks

| Check | Result |
|---|---|
| Native, whole workspace | 628 passed / 0 failed / 4 ignored; clippy clean |
| `tools/unity.sh check` (after the ffxu-dev merge) | FFXU compile ok |
| `unity.sh test EditMode "Save"` | 150: 148 passed / 0 failed / 2 skipped |
| Sweep 7 15 27 (x-left, player b5f980ced) | 3/3 PASS, 3 exact map/update matches, median / worst mean RGB difference 6.92 / 9.22 |

Live runs on x-boss (headless), all PASS:

| Devsave | Area | Entered by | Start distance from sphere | File return entrance | Esc load | Title load |
|---|---|---|---|---|---|---|
| 53 | Thunder Plains (kami03, map 162) | 2 | 1069.0 | 3 | entrance 3, 0.0 | entrance 3, 0.0 |
| 51 | kami00, map 140 | 0 | 402.1 | 3 | 3, 0.0 | 3, 0.0 |
| 46 | map 82 | 0 | 142.8 | 7 | 7, 0.0 | 7, 0.0 |

Pictures I looked at: `shots/53/sphere-load-0-devsave.png`, `shots/53/sphere-load-2-title.png`, `shots/51/sphere-load-1-esc.png`, `shots/51/sphere-load-2-title.png`, `shots/46/sphere-load-1-esc.png`. In each, Tidus stands beside the save sphere. The owner's saves were not used.

## Owner check

Thunder Plains (or any area): enter the area, walk to a save sphere and save. Load that save from the Esc menu, and again from the title. Both times the party should stand at the sphere, not at the area's entrance. Saves made before this build (for example 242, and 246 made from it) keep their old entrance; make a new save at a sphere to check.
