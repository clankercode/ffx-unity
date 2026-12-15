ready c63068b4e

# B399 primer-guide: report

Lane `lane/primer-guide`, worktree `/data/projects/ffx-unity-wt/primer-guide`. Code head is c63068b4e; this report is
committed on top of it.

## Mod API

**27.** On ffxu-dev, 25 is blitz-scorers-cheat and 26 is B416 save-editor-1 (landed f9daf1332). I merged ffxu-dev into
the lane (c63068b4e) and resolved the five conflicts by keeping both sides:

- `CurrentApi = 27`;
- `Api26` and then `Api27` in ModHost;
- `IModPlaces` and `IModSaveEditor` both on ModRuntime;
- the API 26 and API 27 sections of docs/modding.md in that order.

Watch out: lane/mix-tracker (B421) also sets `CurrentApi = 26`, the number save-editor now has, so it must renumber to
28 or later when it merges.

## Commits

| Commit | What |
| --- | --- |
| d36709f1e | API 27 (`ffxu.places.name`, the window callback `on_fold`), `guide.lua` with primers grouped by region in the game's place names, the guide in Primer Helper's window and the NavMap window, Esc › Mods › Primer Guide rows, tests, docs |
| 96784ffc9 | merge ffxu-dev |
| 58b64dcaf | `ModHost.ToggleFold` sets `LayoutDirty` (a fold by title click redraws at once); NavMap and guide self-test steps |
| cfc075598 | The open region's primers sit right under its row: the region list splits into `guide-regions` and a second list, `guide-rest`, for the later regions. Place names are cached once per language and menu rows are re-sent only when their label changes, so a redraw stays inside the 4 ms event budget (it was going over, and `Api18PrimerHelperAllocatesNothingWhileNothingChanges` failed with 177 allocations because the mod was stopped) |
| c63068b4e | merge ffxu-dev (save-editor API 26); primer-guide stays API 27 |

## Tests

These are the filtered EditMode runs the brief asks for.

- On cfc075598, filter `Modding|PrimerHelper|LuaApi|ModWindows|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`: **249/249**, 0 failed, 0 skipped.
- On the merge c63068b4e, the same filter plus `SaveEditor|BattleInfo`: **273/273**, 0 failed, 0 skipped. I added
  `SaveEditor` because it came in with the merge, and `BattleInfo` because its allocation test compares CurrentApi with
  CurrentApi−1.
- Earlier in the lane, `TasksGoWithTheirModOverAHundredReloads` failed once (1 mod left alive) and passed on the rerun.
  This lane doesn't touch that code.

## Live runs (x-left, `tools/xleft.sh`)

The primer-helper runs used the cfc075598 build. Both passed:

- 20261216-023431-58981, classic, 1280×720;
- 20261216-023431-58982, remastered, 1680×720.

> PASS: developer save: 0x000007f known; scanned 4 saves in 30 ms (14 ms on the remastered run) (107520 bytes),
> union 0x1ffffff (25); learned from the saves and all 26 (0x3ffffff) after cheat-off refusal; quick save Q-1 + reload
> keeps all 26; 0 Al Bhed line(s) drawn in full

Both runs also log `guide open rows: … [Known: 7/26][ / v Highroad (2 missing)][VIII · Highroad - Agency][IX ·
Highroad - Newroad, North][ / > Mushroom Rock …`, which shows the primers right under the open row. The self-test also
checks that the first primer item directly follows `guide-regions`.

The NavMap / airship-helper runs used the 58b64dcaf build. All four passed:

- 015720-3269178: classic, 1280;
- 015720-3269179: remastered, 1680;
- 015754-3283080: remastered, 1280;
- 015754-3283081: classic, 1680.

> primers folded title='> Al Bhed Primers 25/26' … height:56.25
> primers open title='v Al Bhed Primers 25/26' … height:105.00
> PASS: shot-only ok screen=… title='> Airship Destinations (9/9)'

I did not rerun the NavMap runs after cfc075598. That change only affects the open-region layout, and those runs open
no region. The 014728 runs before 58b64dcaf are where the bug showed: the open title stayed "> …". Two of them also
stalled on the airship walk while four players ran at once.

Logs are in `.scratch/primer-guide/live/` (the `navmap-*.log` files are the passing NavMap stamps).

## Pictures (`.scratch/primer-guide/pics/`), each one viewed

- `classic-1280-01g-guide-open.png`: Mi'ihen field. The window at top right shows, in order:
  - "Al Bhed Primers (7/26)", the missing list, Save 250 (18) / Autosave (2), and the buttons;
  - "Known: 7/26", then "v Highroad (2 missing)" with "VIII · Highroad - Agency" and "IX · Highroad - Newroad, North"
    directly under it;
  - 7 folded regions (Mushroom Rock … Sanubia Desert), "6 more regions: Esc › Mods › Primer Guide", and Close window.

  The order is right.
- `remastered-1680-01g-guide-open.png`: the same window and order at 21:9.
- `classic-1280-01b-primers-folded.png`: NavMap with the folded "> Al Bhed Primers 25/26" between the HELP bar and the
  "> Airship Destinations (9/9)" window.
- `classic-1680-01b-primers-folded.png`: NavMap at 1680×720. The folded "> Al Bhed Primers 25/26" sits left of and just
  below "> Airship Destinations (9/9)", over the map, with no overlap.
- `remastered-1280-01b-primers-folded.png`: the same placement at 1280×720, clear of the HELP bar and the airship
  window.
- `classic-1680-01c-primers-open.png` and `remastered-1280-01c-primers-open.png`: open "v Al Bhed Primers 25/26 /
  Known: 25/26 / > Omega Ruins (1 missing)", left of the airship window, with no overlap.
- `classic-1280-01c-primers-open.png` and `remastered-1680-01c-primers-open.png`: the same open window at the other
  sizes.
- `classic-1280-01-window.png` and `remastered-1680-01-window.png`: Primer Helper's main window on the field.

## Still open

- The compilation-sphere screen can't be reached from developer saves, so I pictured the guide in the pinned field
  window, not on that screen.
- The NavMap window title reads "Al Bhed Primers N/26". It has no "(…)" like the airship window, because the count is
  in the title itself.
- A full primer-helper redraw still takes about 2–3 ms of the 4 ms budget. Most of that is outside the guide (the
  missing list and the save rows). A larger guide could get close to the budget again.
- `TasksGoWithTheirModOverAHundredReloads` flaked once (see Tests).
- The airship walk stalled when four players ran at once on x-left. The runs pass when started in pairs.
- No review has run yet.
