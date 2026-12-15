# B402 battle-ui-polish: steady enemy bars, skip empty results, nicer boss-bar blur, Mimic's CTB face

Owner reports, builds 194/195, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves (none were copied).

1. `.scratch/owner-2026-12-15d/reports/2026-12-15_1815_nagi05_a/` (Cavern of the Stolen Fayth battle, Dark Element A/B, ×3): "on some enemies like
   these, the health bar dances around much too fast (the badges too). whatever point they anchor to, we might be
   able to pick a better one that isn't so active (esp at higher game speeds)"
2. `.scratch/owner-2026-12-15d/reports/2026-12-15_1834_nagi00/` (Calm Lands, results after fleeing, ×2): "When fleeing, most of the time we'll get
   0 on the battle results screen. if it's fully empty (no gil, no AP, no items) then automatically skip it please."
3. `.scratch/owner-2026-12-15d/reports/2026-12-15_1842_lmyt01_a/` (Remiem, Anima boss bar): "the blur on the boss bar seems a little low quality.
   whatever technique we use for the glassy-caustics blur look for the menu bg is a really nice blur, maybe we can
   reuse that."
4. `.scratch/owner-2026-12-15d/reports/2026-12-15_1853_omeg00_a/` (Omega Ruins, Mimic): "the mimic's avatar in CTB bar looks kinda average."

## What is known

- 1: The enemy name/HP plates and the badges (B375 overhead-badges, B349 hud-overlaps, `BattleStatuses.cs`, Lua
  `ffxu.badges`) follow a bone that swings with the Dark Elements' floating parts. B375 smoothed the anchor (idle
  jitter 0.34 → 0.008 px), but a fast-moving bone still moves it. Pick a calmer anchor for every monster: e.g. the
  model's bounds centre/top over a short window, or the root plus height, with a dead zone that follows game time
  so ×2/×4 isn't jumpier. Pin a picture of where it sits now.
- 2: `Runtime/UI/BattleEndView.cs` (B50, B106, B360). The screenshot shows "+0 gil", "No items", "No equipment" and
  an empty "AP earned". Skip the screen only when everything is empty. Keep the game in step: tap through its own
  results state as a confirm would, at ×1 and ×4. A level-up, a steal or any item means the screen shows as before.
- 3: The boss-bars mod (`StreamingAssets/mods/boss-bars/`, B320) and its backdrop blur. The menu background uses
  the caustic-glass blur (R3, B30 menu-blur, `PcMenuBackdrop`, `FieldMenuBackdrop`). Reuse that blur
  (shared, cached, cheap) for the bar's backing instead of a second, weaker blur.
- 4: CTB portraits (B37, B87 portrait-outline, B353 ctb-chains, `CtbBar.cs`, `BattlePortraits.cs`). The Mimic's
  portrait is a tiny dark blob in a big empty circle (see the zoom of the CTB column). Fix the framing class: small
  or mostly empty monsters should fill the portrait (crop to the drawn pixels' bounds, with a minimum fill), and
  dark ones need contrast. Do a census of how much of each monster's portrait is filled (the share of drawn pixels)
  and list the worst ones.

## Do

Fix each one as a class, not only for this monster. Each fix is its own commit, with a test that fails first
(anchor steadiness on recorded bone paths, the empty-results rule, the shared blur source, a minimum portrait
fill). Keyboard, pad and mouse all still work.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Battle|BossBar|Ctb|Portrait|Badge|Results|BattleEnd|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-ui-polish`, developer saves only: a Dark Element or
  another floating-part monster at ×1/×3 (a short 60 fps clip of the bar, before/after), a flee with empty
  results, a boss bar before/after, and the CTB column with Mimic or another small monster. Use both looks.
  Look at every picture and say what it shows.
