ready 4de6432ed

# B379 mod-toast-fit

**Cause.** B370 cut the host's refusal toasts to the feed's 380 px row; seven other toasts for a mod passed their text on: `ffxu.ui.toast`, a stopped mod, a refused clip, a cheat's answer. The row's clip cut a long one mid-word.

**Fixes**
- 793d6389b: the red test.
- 845b333a9: the host shows a toast for a mod from one place, each cut to a word's end with "…".
  - A mod's own toast: B370's name rule when it leads with its own name ("Grant AP &…: not in battle (results pay AP)"), else the row's cut.
  - A regular row has its own width table: its letters are 1.25 px narrower than bold, so B370's measure would cut "Primer Helper: a scan is already running" for nothing.
  - A name narrower than 110 px takes only what it is.
  - What was said is kept whole (`ModHost.ToastWhole`) for the Esc › Mods page's note.
  - grant-ap's battle toast says "(results pay AP)".
- 4de6432ed: `docs/modding.md`, the Limits paragraph.

**Failed first.** `runs/red-run2.xml`: 2 tests, 0 passed. grant-ap's toast 494 px; three texts of 701, 539 and 622 px not cut.

**Census.** Host: 8 places showed a toast, 1 now; 6 callers. Bundled mods: 5 toast sites, 6 texts, 2 over the row: grant-ap (494 px, now 355) and Primer Helper's "primer data is not available in this FFXU" (459 px; unreachable in FFXU; listed as "Primer…: primer data is not available…").

**Cost.** A sum over a toast's characters when raised. Not benchmarked.

**Checks**
- `tools/unity.sh check`: "FFXU compile ok".
- EditMode `Modding|Toast|Pickup|Cheat|Primer`: 210 tests, 209 passed, 0 failed, 1 skipped (primer scan timing: no saves folder). `runs/green3.xml`.
- `check-privacy`: clean. No player run (the feed is unchanged); no pictures.

**For the reviewer**
- Regular rows use the new table, not B370's measure; error rows keep B370's, which is 0.76 px under on a space and 2.65 px under on `\`: untouched.
- A refused clip reads "Mod X: ffxu.anim.override: motion…": its reason is off the row (as before); log and note keep it. Three pins of other lanes' tests changed.
- The Mods page note: compiled, not tested.
- A line break ends the row: a toast too wide for it ends there. A tab counts 29.5 px (drawn 27.5).

**Leftovers.** `.scratch/mod-toast-fit/`: `runs/` (logs and results), `tools/` (the width calculator), three glyph-width lists.
