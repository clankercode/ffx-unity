# B580 endgame-battle-ui: boss-bar diamonds, damage numbers under the wrong chip, grey ghost numbers, FINAL FORM blur, Yu Yevon's effect, an Auto-Life option

Owner reports, build 270, Remastered, Sin · Dream's End (Braska's Final Aeon, Yu Yevon). Read only their text,
screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-20y/reports/2026-12-20_1648_sins06/`: "The diamonds on multistage bosses (via bossbars
   plugin), they don't look clean and smooth and properly antialiased." (the form diamonds under the bar's middle)
2. `.scratch/owner-2026-12-20y/reports/2026-12-20_1650_sins06/`: "yu pagoda left shows -59k damage which was the damage
   auron just did to the boss". Screenshot: "-59,582" drawn under the YU PAGODA (LEFT) chip, half hidden by it.
3. `.scratch/owner-2026-12-20y/reports/2026-12-20_1650_sins06_2/`: "the "Final Form" behind the boss name is just a
   little bit too blurry. It's good, and close to what it needs to be but maybe like 80% of current blur would be good"
4. `.scratch/owner-2026-12-20y/reports/2026-12-20_1655_sins07/` (Yu Yevon's first stage, Goatbird): "old damage numbers
   in gray once again drawn via bossbars, not sure why". Screenshot: grey "-63,552" under the left pagoda chip.
5. `.scratch/owner-2026-12-20y/reports/2026-12-20_1710_sins07/`: "the texture effect for yu yevon after pagodas join is
   a bit broken". Screenshot: black screen with one soft white glow in the middle, party panel and CTB list drawn.
6. `.scratch/owner-2026-12-20y/reports/2026-12-20_1704_sins07/` (idea): "mode to disable autolife in yu yevon battle.
   Off by default (so it's like the base game), but can be turned on to make the ending significantly harder."

## What is known

- Boss bars: `StreamingAssets/mods/boss-bars/` (B320 boss-bars, B338 kill/overkill, B429 boss-bars-aeons, B340
  final-form-blur, B472 gray-damage-ghost). B472 fixed a grey ghost number once; item 4 says it is back (or a second
  path: part chips). Item 2 looks like the same class: a number from the main target attributed to (or drawn at) a
  part chip.
- Item 5: Yu Yevon's join effect (Remastered); compare with Classic on a developer save before deciding it is ours.
- Item 6: a gameplay option, off by default; a mod setting (Lua, per the mods-first rule) is preferred.

## Do

1. Diamonds: draw them anti-aliased at every UI scale (SDF or a supersampled mesh), crisp at 1080p and 4K.
2. Damage numbers: every number belongs to the battler that took it and is drawn at that battler's chip/bar; no
   number from an earlier hit or another battler (fix the class: part chips, multi-part bosses, kills). Find why
   B472's fix doesn't cover this. Tests that fail first.
3. FINAL FORM blur at about 80% of today's (one constant, with the reason in a comment).
4. Yu Yevon's join effect: reproduce on a developer save in both looks; fix if ours, or report the game does the same.
5. The Auto-Life option (off by default) for the final battle; say in REPORT.md how it is done and which mod/setting
   holds it.

## Checks

`tools/unity.sh check`; `python3 -I tools/check-test-filter.py "<filter>"` then `tools/unity.sh test EditMode
"BossBar|DamageNumber|Battle"` (adjust); live pictures with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/endgame-battle-ui`,
developer saves only (Sin end or the Monster Arena with a multi-part boss); sweep `7 15 27` if drawing changes.
