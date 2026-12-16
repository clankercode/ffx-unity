ready 162ca7e49

Lane B477 jecht-sphere-count, branch `lane/jecht-sphere-count`. Lua only; no C# product change.

## Built
- **Count in every room:** a window in the field's bottom-left corner, folded to its title `Jecht Spheres: n/9`;
  a click unfolds a bar and a note. Settings › Mods › Count window (on by default) hides it.
- **Esc › Mods:** an action `Jecht Spheres: n/9 found` that reads the count again and toasts it.
- **Toast:** `Jecht Sphere n/9` when a read finds one more than the last, after a room that showed a sphere to take.
- **Reads:** once per room load, every 16 updates only while the room shows a sphere to take, once per setting
  change. Nothing runs on an update in other rooms.
- **Not built:** "which areas still have one": the Lua API has no bit-to-room or place name.

## Commands and results
- `tools/unity.sh test EditMode "ModdingApi37|JechtSphere|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  before the Lua change: `total="9" passed="3" failed="6"` (the six new tests);
  after: `total="296" passed="296" failed="0" skipped="0"`.
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`.
- `tools/xleft.sh run --headless --timeout 300 -- --mods --devsave=91 --look=remastered|classic --map-shots=DIR`,
  and once with `--map-jump=235,0`: `ffx map: PASS`, `1 mod marker(s)` in the sphere room,
  `0 exception/error line(s)` in each log.

## Pictures (in `.scratch/jecht-sphere-count/`, the five runs' logs beside them)
`map-rem.png`, `map-cla.png`: the folded title bottom-left, `> Jecht Spheres: 2/9`, clear of
the minimap and the encounter panel, in both looks. `map-sphere.png`: the same count in a room with a sphere to
take. The earlier `--shot --hold-shot` pictures (`field-rem.png`, `field-cla.png`) show no FFXU HUD at all, so
no window either.

## Known not to work, and for the next lane
- The cause of the `--shot --hold-shot` picture's missing HUD was not looked into.
- A save loaded while standing in a room whose sphere is to take, with exactly one more sphere, also toasts.
- B400 can share `progress()`'s mask; the two new dynamic toasts are listed in `ModdingToastFitTests`.

## Owner check
Load any save: the bottom-left title shows `Jecht Spheres: n/9` in every room. Click it to unfold; Settings ›
Mods › Count window hides it. Esc › Mods shows the same count. Take a sphere: a toast `Jecht Sphere n/9`
appears and the title counts up.
