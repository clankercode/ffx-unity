# B415 grant-spheres — REPORT

Lane: B415 grant-spheres (`lane/grant-spheres`), worktree /data/projects/ffx-unity-wt/grant-spheres.
Brief: docs/lanes/briefs/B415-grant-spheres.md.

> **Amended by the review (2026-12-16, `.scratch/grant-spheres/REVIEW.md`):** the cheats-off lock is now per section,
> not per mod: a section declared `cheats = true` on `ffxu.menu.section` locks while "Allow cheat mods" is off, an
> unmarked section never does, and a mod below API 26 cannot set it (the rule landed with B416, as mod API 26). The
> whole-mod rule described below also locked the non-cheat rows of airship-helper and primer-helper. The button labels
> are no longer names written in the mod (v3.1.0): the mod carries IDs only and takes each name from the game at run
> time, in the player's language (`ffxu.data.item_name`, mod API 29: the lookup the grant toasts use; a neutral
> `item 0x2046` before a game is loaded). Rows are split by the width of their label as well as by count, so no
> language reads a cut row heading. The native test reads the IDs from `main.lua`, and no game text is in git.

## What changed

- **grant-ap main.lua rewritten (v3.0.0)** — `unity/FFXUnity/Assets/StreamingAssets/mods/grant-ap/main.lua`:
  the old single "Spheres (+99)" row became five collapsible sphere groups, each sphere with a ×1 and a ×99
  button pair (Basic Spheres; Magic & Skill Spheres; Key & Level Spheres; Stat Spheres; Travel Spheres:
  Clear/Return/Friend/Teleport/Warp), plus the kept "All 4 ×99" row in Basic. Labels use the kernel's own
  names with the " Sphere" suffix dropped ("Power ×1" / "Power ×99"; every label ≤ 32 chars). Rows are
  ≤ 8 buttons (≤ 4 spheres per row, split as needed): 18 rows / 7 sections total, within the host's
  MaxActions=32 / MaxSections=16 / MaxButtonsPerRow=8 caps. Nothing per-frame: the mod registers static rows
  at load and refreshes member labels on `map_loaded` only.
- **Sphere IDs from the data** — the mod grants by **numeric ID** (`0x2000` + the kernel item table index).
  Chosen over adding slugs: no new host API surface, and the kernel's English names already carry the
  identity. The 30 spheres are contiguous `0x2046..0x2063` (Power, Mana, Speed, Ability, Fortune, Attribute,
  Special, Skill, Wht Magic, Blk Magic, Master, Lv. 1-4 Key, HP, MP, Strength, Defense, Magic, Magic Def,
  Agility, Evasion, Accuracy, Luck, Clear, Return, Friend, Teleport, Warp).
- **IDs pinned by a native test, not an in-Lua scan (deliberate deviation, measured)** — the brief asked the
  mod to read the kernel item table; a measured in-Lua full scan is **~2.9 ms per record × 112 records =
  329.7 ms** (native `kernel.values` op, .scratch/grant-spheres/sphere-scan.log), three times the mod's
  100 ms load budget — the mod would be stopped at load. Instead the mod carries the pinned list and the
  native test `cheats::grant_ap_sphere_list_matches_the_kernel` (native/ffx-unity-core/src/cheats.rs) reads
  the real kernel item table through the game directory and asserts the exact (id, name) list — a wrong or
  stale ID fails the test.
- **Cheats-off lock as a host rule (one rule, no new Lua API)** —
  `ModRuntime.PublishActions` sets `ModActionGroup.CheatsLocked = manifest.Cheats && !CheatsAllowed` and
  republishes when `Allow cheat mods` flips (B415 condition added to the existing B290 republish); the Mods
  page (`ModActionsView`) forces a locked group's sections collapsed, refuses expansion, greys rows via the
  new `.pc-mod-locked` USS class (pc-menu.uss), and swaps every description for the note
  "Cheats are off — turn them on in Settings › Mods › Allow cheat mods.". Flipping the switch rebuilds the
  page usable at once, no mod reload. A click that still gets through (the filter, for example) reaches the
  mod, whose own cheat gate refuses with the existing toast. Covered by two new EditMode tests
  (`ACheatsLockedGroupIsCollapsedAndRefusesToExpand`, `UnlockingCheatsRepublishesTheGroupUsableAgain`) and
  a live check in `ModActionsSelfTest`.
- **Lead checks on the first stills, fixed with tests** — (1) the cheats-off note showed twice (help line +
  status line): `SetCollapsed` no longer sets the note; `SelectedDescription` already shows it once on the
  description line for every locked row (EditMode assertion flipped to "the status line must not repeat it").
  (2) a selected row could stay half-clipped under the help text when it was just built (section expand,
  filter): `Move` now queues a deferred re-scroll that `Tick` runs once layout has landed, and the test
  `SelectingARowScrollsItFullyIntoViewAfterAnExpand` selects **every row of a 31-row expanded section** on a
  real editor panel and asserts each is fully inside the scroll viewport. (3) locked rows read as greyed,
  not just dimmed: `.pc-mod-locked` now mutes the section title/count and action/button text to the
  disabled-row convention colours (`#a3adae`, counts `#6f8285`), pinned by
  `LockedRowsHaveMutedTextInTheStylesheet`.
- **docs/modding.md** — grant_item now documents numeric IDs `0x2000..0x206f` plus the slug list, and the
  cheats-off section/row lock rule. mod.toml bumped to 3.0.0 with an updated header comment.
- **Tests updated for the new layout** — `ModdingApi16Tests` (bundled grant-ap structure/grants; battle
  refusal now clicks `sph-basic-row1`/`x1-8262`), `ModActionsViewTests` (2 new locked-group tests),
  `ModActionsSelfTest` (live: locked page while cheats off → still + refusal; unlock republish; sphere
  group expansion; ×1/×99 grants of Warp, Teleport, Friend and Blk Magic with inventory counts logged
  before/after each grant; All 4 ×99; S.Lv grant; Status page).

## Checks

| Gate | Result |
|---|---|
| `tools/unity.sh check` | PASS ("FFXU compile ok"); re-checked after the derived-row-count selftest fix and again after the lead-fix round |
| EditMode filter (union: Modding/Cheat/ModActions/…) | PASS 255/255 (final); the lead-fix round adds `SelectingARowScrollsItFullyIntoViewAfterAnExpand` (every row of a 31-row expanded section fully inside the viewport on a real editor panel) and `LockedRowsHaveMutedTextInTheStylesheet`; ModActionsViewTests alone 22/22 |
| `tools/native.sh clippy` | PASS (first run: compile error E0277 in the new test itself — `Vec<(u64, String)>` vs `&[(u64, &str)]`; fixed by collecting the expected list into owned strings; re-run clean, exit 0) |
| `tools/native.sh test linux` | PASS exit 0 — 770 + 72 + scattered suites, 0 failures; the pinned `cheats::grant_ap_sphere_list_matches_the_kernel` passes against the real kernel item table |
| Live run (x-boss, headless, devsave 7 only) | **PASS** — `ffx selftest: PASS (selftest-mod-actions: …)`, run log `.scratch/xleft/20261216-000117-60590.log`; 31 mods with 385 actions loaded; retaken after the lead fixes (see below) |

## Live verification (FFXU_XLEFT_DIR=/data/shared/ffxu-runs/grant-spheres)

First run failed on a **stale selftest expectation, not B415's code**: the Mods list page shows
`groups + 1` rows since B396 added the always-last Logs row, but the self-test still expected
`groups` rows (31 vs 32). Fixed by deriving the expectation (`ModActions.Groups.Count + 1`) per the
lead's note; second run PASS.

After the lead-fix round the player was rebuilt and the self-test re-run (stamp
`20261216-004509-1313956`, exit 0, PASS): the log confirms the three fixes live —
"cheats off: sections collapsed and greyed, expansion refused, **note shown once on the
description line**" — and 05b/05c/05d were retaken (also copied to `.scratch/xleft/b415-shots/`).

- Stills (fetched to `.scratch/xleft/b415-shots/`):
  - cheats off, sections collapsed and greyed, expansion refused: `05b-cheats-off-locked.png`
  - cheats on, sphere sections expanded (`05c-cheats-on-spheres.png`), after grants `05d-spheres-granted.png`
  - context: `01-esc-mods.png`, `02-scrolled.png`, `03-filter.png`, `04-refused.png` (toast "cheats are off"),
    `05-granted.png` (S.Lv), `06-f10-settings.png`, `07-f10-mods.png`, `08-status.png`
- Lock rule verified live: with cheats off the grant-ap page shows 7 collapsed section headers, rows greyed,
  description = `Cheats are off — turn them on in Settings › Mods › Allow cheat mods.`,
  expansion refused (still 7 rows), and a filter-reached click refused with the existing toast
  ("cheat mods are off (Settings › Mods › Allow cheat mods)"). Flipping the setting rebuilt the page usable
  at once — no reload.
- Inventory counts before/after each grant (from the run log):

| Grant | before | after |
|---|---|---|
| Warp ×1 | 0 | 1 |
| Warp ×99 | 1 | 99 |
| Teleport ×1 | 0 | 1 |
| Teleport ×99 | 1 | 99 |
| Friend ×1 | 0 | 1 |
| Friend ×99 | 1 | 99 |
| Blk Magic ×1 | 0 | 1 |
| Blk Magic ×99 | 1 | 99 |

  Overflow note from the mod itself ("1 past 99 dropped") shown in the grant notes; the All 4 ×99 row then
  topped Power/Mana/Speed/Ability to 99 each and the self-test verified the inventory
  ("Power/Mana/Speed/Ability Spheres all at 99"). S.Lv grant: total AP 17 → 30, S.Lv 1 → 2.
- Filter cost: 10 rebuilds over 385 actions = 0.684 ms each (per-press, not per-frame).

## Commits

- `b4572af53` lane(grant-spheres): sphere x1/x99 groups in bundled grant-ap
- `74fec290f` lane(grant-spheres): grey out and lock mod sections while cheats off
- `bea6c18e4` lane(grant-spheres): tests and selftest for sphere grants and the lock
- REPORT (this file) committed last.

## Open items

- None known.
