land with follow-ups
reviewed head 494eda135

Fixed:
- important, ModRuntime.cs:1740: the cheats-off lock was whole-mod, hiding the non-cheat rows of mods on by
  default. Now per section, `cheats = true` on `ffxu.menu.section` (ModHost.Api16.cs:35; B416's API 26);
  grant-ap marks all 7.
- important, pc-menu.uss:142: the locked page had no visible cursor. Fixed.
- important, main.lua:81, 97: the 30 button names were hard-coded English. Now the game's text through
  `ffxu.data.item_name` (API 29: ModHost.Api29.cs:26); `item 0x2046` until a game loads.
- bug, main.lua:47: a sphere grant refused in battle gave AP's reason. Fixed.
- bug, main.lua:150: the native pin failed in French ("66 characters, the host cuts at 64"). Rows now split
  by label width: 9 to 12 a language, widest 63.
- Test gaps: all 60 sphere buttons ran (ModdingApi16Tests.cs:486), names (:535), rows (:595), lock per
  section (:711), cut labels (ModActionsSelfTest.cs:294).

API number 29 (26 B416, 27 B399, 28 B421: ModManifest.cs:17, ModdingTests.cs:1523, docs/modding.md:1400).
No other lane branch holds 29; a later one renumbers.

Last merge `3c88580cb` took ffxu-dev `54105dcbf`; conflicts in ModManifest.cs, ModdingTests.cs,
ModRuntime.cs, docs/modding.md resolved, 29 kept. Dry run onto `0a0fd6411`: clean.

Checks (before, after):
- clippy: exit 0, `clippy exit 0 (412 s)`
- native: 875/0/4, `nativetest exit 0 (469 s)`, 903 passed, 0 failed, 4 ignored, pin ok
- compile: `FFXU compile ok` both, `check exit 0 (84 s)`
- EditMode: 262/262, `editmode exit 0 (83 s)`, 328 passed, 0 failed, 0 inconclusive
In between: one compile error and three wrong expectations of mine, fixed; one run had 3 inconclusive from
another live player, rerun clean.

Not seen live: the rewritten self-test (compiles, not run); no non-English page.

Follow-ups (other lanes' files): airship-helper (main.lua:286), primer-helper (:453), blitz-scorers-editor
(:90, :135) declare no `cheats = true`; their cheat rows stay listed with cheats off, refused at the gate.
