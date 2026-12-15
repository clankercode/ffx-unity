# B419 mimic-look: Mimics in Omega Ruins look less impressive than the game's; are we drawing all of them?

Owner report, build 198, Remastered. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or copy
a report's saves.

1. `.scratch/owner-2026-12-15f/reports/2026-12-15_2301_omeg00_a/` (Omega Ruins, map 258 `omeg00_a`, a battle with
   Zaurus + Mimic): "Mimics i think looked more impressive in the base game, are we drawing everything for them that
   we should?"

## What is known

- The screenshot (Remastered) shows the Mimic as a small dark shape at the Zaurus's feet, partly hidden by fire
  effects; in the stock game the Mimic is a large treasure chest monster with its lid, tongue and glow.
- Battle models: B191 battle-models (collapsed bones, census rules), B92 multipart-battle (multi-part monsters),
  B174 backfaces, B372 mirrored-models, B165 shadows-outlines; effects B383 summon-fx. Hidden parts: B22
  baaj-models ("hidden parts").

## Do

1. Compare what the game draws for the Mimic (every mesh part, texture, material/blend mode, effect attached to it,
   its idle animation and scale) against what FFXU draws, in both looks. Find a developer save or a `--battle`
   formation that has a Mimic (Omega Ruins); say which.
2. Fix the class, not the instance: if parts are missing, black, too small or mis-blended, find the shared cause
   (other monsters with the same part kinds, census over battle monsters) and fix it for all.
3. Tests that fail first for the cause found (census rule or reader test).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleModel|Census|MultiPart|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (adjust to the files touched); native tests if native changes.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mimic-look`, developer saves only: pictures of the Mimic in both
  looks before and after, close and at the battle camera, and of any other monster the fix changes.
