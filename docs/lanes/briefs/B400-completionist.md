# B400 completionist: a bundled Lua mod with a checklist of collectibles, and a "what's left here" window on the airship screen

Owner request 2026-12-15 (in chat): "a 'completionist' plugin too that shows a checklist of groups of stuff like
'Al Bhed Primers (17/26)' and 'Celestial Weapons (2/7)' and 'Jecht Spheres (3/10)', 'Dark Aeons (0/x)', etc. It can
have a helper window on the airship location select screen too that shows anything in the currently selected region
that isn't collected/achieved yet."

Starts after B399 primer-guide (shares the primer data and the NavMap window placement).

## What is known

- Research (glm-5.3-flash, 2026-12-15): `.scratch/research/completionist/groups.md` (main tree): each group's members,
  regions, how to read the done state from the save (offset/bit/key item, with source) or "not found", and the
  airship destination → region table. Use only reads with a source; groups without a reliable read are left out (say
  which in the REPORT) rather than guessed.
- Research result: there are verified reads for primers, cloister and Destruction Sphere treasures, celestial
  weapons (acquired, half power and full power), dark aeons and Penance, optional aeons, lightning dodges, arena
  captures, chocobo records, cactuars, the airship, overdrive modes and Blitzball. Twelve groups have no read yet
  (groups.md lists them; Jecht Spheres and the story aeons are among them). Find a read for them from the game's
  event scripts (`.ebp` census, as B384 did) or leave them out.
  ff33's `docs/control/protocol.md` "sidequests" section reads the same offsets, so use it as a cross-check.
  On the NavMap, key the region on the current room id, as groups.md recommends.
- Existing read-only Lua APIs: `ffxu.primers`, `ffxu.airship.destinations()`, `ffxu.blitz` (`docs/modding.md`).
  Native readers in `native/ffx-unity-core/src/` (save, blitz, airship); `upstream/ffx-rust/docs/formats/save.md`
  (~l.214: `0xc38-0xc91` celestials, airship, Jecht spheres, aeons, dark aeons).
- NavMap `hiku21` (map 382): Airship Helper and (after B399) Primer Helper show windows there. Which destination the
  cursor is on: find it (the event script `hi/hiku2100` / the list's map parts, B380, B329) and expose it read-only.

## Do

1. **Native + Lua API (read-only, versioned API bump: ffxu-dev is at API 42; take **44** (another lane takes 43)):** one `ffxu.progress` (or similar) call returning each group's
   members and done state from the save, cached until the save changes, no per-frame allocation; plus the NavMap's
   currently selected destination. Bounded host work (B396's rule: host work isn't charged to the mod's budget).
2. **Bundled mod `completionist`** (on by default, Esc › Mods): a window listing each group as one collapsible row
   "Celestial Weapons (2/7)", expanding to its members (done ✓ / not), with missable marks. Groups at least: Al Bhed
   Primers, Celestial Weapons (with crest/sigil steps if readable), Jecht Spheres, Aeons, Dark Aeons (count from the
   game's data for this version), plus whatever else the research gives a reliable read for.
3. **Airship screen:** on the NavMap a compact window "Left in <selected region>" listing only what isn't done in
   the selected destination's region, updating as the cursor moves; placed with the other helper windows without
   overlap (both looks, 16:9 / 21:9).
4. Text from the game's own localized data where the game has it (item, weapon, aeon, place names); FFXU's own words
   only for group titles.
5. Tests that fail first: group counts on synthetic save bytes (known masks → expected counts), the region filter, the
   NavMap selection read, no allocation per frame while the window is open.

## Checks

- `tools/native.sh clippy` and `tools/native.sh test linux` if native changes; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Modding|LuaApi|ModWindows|Completion|Airship|QuitCodes|SelfTestRetapGuard|FloatSortGuard"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/completionist`, developer saves only (an early save and a late one
  with the airship): pictures of the checklist and of the NavMap window on two different selected regions, both looks.
  Look at every picture and say what it shows. Cost with the window open (main thread mean + p95).
