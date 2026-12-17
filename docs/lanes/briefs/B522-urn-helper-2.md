# B522 urn-helper-2: the Magic Urn helper loses the right urn after the first pick

Owner reports, build 234, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-17e/reports/2026-12-17_2203_nagi05_a/` (Cavern of the Stolen Fayth): "magic urn helper was right the first time, but then
   after that it didn't show it, which I think isn't correct, one of them is right. Or maybe it's decided after the
   fact? IDK but let's fix this". The screenshot is Mods › Logs: `pick 0 trap slot 20 real slot 20 right slot 21
   hit_mask 16 outcome 100`, then `pick 3 ... right slot 20`, then `pick 3 hit_mask 17: no right urn`.
2. `.scratch/owner-2026-12-17e/reports/2026-12-17_2209_nagi05_a/`: "yeah bug still happening with the magic urn helper."
3. `.scratch/owner-2026-12-17e/reports/2026-12-17_2211_nagi05_a/`: "the only way i can tell for magic urn which i'm targeting is the bossbars fiend
   health bars (expands on targeted). This is good, but really one of the solutions should be the target moving. If
   need be, we could make a custom fix just for magic urn fights so that it indicates the position of the targets
   correctly."
4. `.scratch/owner-2026-12-17e/reports/2026-12-17_2213_nagi05_a/`: "okay i got lucky, but now also no right urn apparently."
   `.scratch/owner-2026-12-17e/reports/2026-12-17_2213_nagi05_a_2/`: "oh tho i did get a 3rd right before failing too".
   `player-log-tail.txt` of these: `pick 4 hit_mask 17: no right urn`, `pick 4 hit_mask 29: no right urn`.

## What is known

- B516 magic-urn-helper (`.scratch/landed/magic-urn-helper/`, mod `StreamingAssets/mods/magic-urn-helper/`, API 46)
  reads the pick and the right slot from the game's storage. Its rule finds no right urn once `hit_mask` has more
  than one bit (17 = 0x11, 29 = 0x1d): the urns already hit are probably excluded wrongly, or the game re-picks the
  right urn after each hit and the helper reads the old value.
- The urn the cursor is on doesn't move (owner item 3): the urn props may not be drawn at the place the game's target
  data says, or the cursor/target arrow isn't shown on them. Boss bars (B320) already know the target.

## Do (fix the class, tests first)

1. Read the m202/m255 and `nagi05_06`/`nagi05_50` scripts again for what happens after each hit: is the right urn
   re-picked, and where is it stored? Write the rule with script offsets in the mod's README. A test with the
   owner's log lines (hit_mask 0, 16, 17, 29) must fail first.
2. The helper must show the right urn on every pick, until the fight ends.
3. Show which urn the cursor is on: the target marker over the urn the game targets (or the urn itself highlighted).
   Use the game's own target data; a urn-fight-only path is fine if the general one can't.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "MagicUrn|Modding|BossBars|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- A live run of the urn fight with a developer save (B516's self-test), through 4+ picks, with stills of the marker on
  each pick: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/urn-helper-2`.
