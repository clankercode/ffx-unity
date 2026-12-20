ready e371f85f5

B580 endgame-battle-ui, mod API 54 (this lane's; B575 moves to 55). Four brief items are fixed, the Auto-Life
option is in, and the Yu Yevon effect is a follow-up. ffxu-dev merged four times (`97a63286e`, `b1eec4e66`,
`617ff25bf`, `e371f85f5`).

## Per brief item: state, change, evidence
- **Diamonds** (1648): fixed, `c7c59cbb5`. Every boss-bar diamond (form gems, faceted fill, outlines, lozenge
  seat, co-boss gem) gets a half-device-pixel coverage ring on each side, sized from the panel's pixels per
  point; crack lines, bar tips and flourishes stay hard-edged. Evidence: `ModHudAaDiamondTests` 7, red first;
  live on x-left (Yunalesca, devsave 100) at 1080p and 4K, before and after read by glm53-flash; sweep
  `7 15 27` 3/3 exact.
- **Part-chip numbers** (1650): fixed, `e0b190f4a`, `72c70d894`, `d68370398`. A part chip's kill number was the
  larger of the blow and its HP (B338's rule), and the blow's amount was the boss's number. Now it is the HP
  the part had, under its own chip (Lua, boss-bars). B472 guarded the game's own number list; this number is
  boss-bars' own float. Evidence: `BossBarsApi14Tests`, red first (59,582 where 5,000 was expected). Seen live
  on x-left (Remastered, devsave 110, `--battle=82,0,8`, auto battle kills the left Yu Pagoda): an orange
  "-1,886" right-aligned at x 891-938 under the left chip, rising from rows 292 to 270 (the chip ends at 251),
  and nothing in the boss band; the killing blow was 9,231, which the old rule showed. My first anchor
  (`08a78ca02`) drew it inside the band, over the boss bar (seen live too): I had the y direction wrong. A
  group's rect counts y down and a float is born at its anchor and rises 30, so `y = 76` keeps it under the
  28-high chip.
- **Grey ghosts** (1655): fixed by the same rule; a part chip can show only its own HP. Evidence:
  `APartChipReadAtZeroHpShowsTheHpItHad` (63,552 gives 5,000, red first); live, the kill above shows one
  number at the chip. The owner's 63,552 case was not seen live (devsave 110's party deals 9,231).
- **FINAL FORM blur** (1650_2): fixed, `f61afa003`. `ModHudAnim.WatermarkFilterRatio` 0.11 → 0.088 (80%).
  Evidence: the watermark tests. Not pictured.
- **Yu Yevon's effect** (1710): not fixed, follow-up. Not reproduced in ten x-left runs (both looks, ×2,
  OpenGLCore; devsave 110, `--battle=82,0,8`); in the first eight the right pagoda outlived the run, and
  today's two clips were read only around the left pagoda's kill. From the owner's report snapshot, the black
  frame is the moment both pagodas are dead: the game hides every actor and runs magic 582, which FFXU draws
  as a dark screen with one glow (an effect gap, not a hang). To see it: devsave 110 (Sin · Dream's End,
  `sins07`) or the owner's `sins07` save; kill both pagodas while Yu Yevon lives.
- **Auto-Life option** (1704): done, `69de1ddd1`, `c667b1d00`, `2f8ebc951`. Bundled mod `no-auto-life`;
  Settings › Mods row "No eternal Auto-Life (Yu Yevon)", off is the base game. On, with "Allow cheat mods" on,
  it calls `ffxu.cheats.clear_eternal_autolife()` (new, API 54) on every update while Yu Yevon (0x1000+176,
  alive) is in the battle, and in no other battle. Native `ffxu_clear_party_eternal_autolife` clears actor
  byte +0x3b (the script's eternal grant) and the statuses-2 (+0x616) Auto-Life bit 0x200: allies only, in
  battle only, only where +0x3b was set, so Auto-Life from a spell or gear, enemies, Yu Yevon's revive and the
  pagodas' Auto-Life stay. With the gate off it asks nothing and shows one toast per battle; the row's
  description names the switch. Evidence: `NoAutoLifeApi54Tests` 11, red first; clippy clean. Seen live on
  x-left (devsave 110, actors read over lua-eval): on + gate on, seven ally actors 0/0; off, 1/200; on + gate
  off, 1/200 and one log line. Not seen live: a knockout with the option on (owner check: devsave 110, the Yu
  Yevon battle).

## Gates
- On `e371f85f5` (final code; the last merge brought only `7eeaf2540`, docs): `tools/unity.sh check` ok; `python3 -I tools/check-test-filter.py` ok
  (8 classes); `tools/unity.sh test EditMode "BossBar|DamageNumber|Battle|ModHudAaDiamond|NoAutoLife|Modding|AbilitiesUnlearn|CaptureFloat|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  1143 run, 1141 passed, 0 failed, 2 skipped (tests that need the game's data).
- The same filter on `b1eec4e66`: 1143 run, 1141 passed, 0 failed, 2 skipped. On `8f5b40740`: 1134, 1132, 0, 2.
- The native plugin changed (`2f8ebc951`): rebuild and install it (`tools/native.sh build linux`,
  `tools/native.sh install-unity linux`) before a player build.
- Run folders removed on x-left and x-boss.

## Decisions
- A part chip shows its own HP, not the blow: a part's blow amount can be the boss's number.
- A part chip's number hangs under its chip, not above it: above is the boss band, where it reads as the
  boss's number; below the chips there is no UI.
- Diamonds and blur are C# (host drawing, below the mod API); the chip rule is Lua; Auto-Life is a Lua mod
  over one binding that needs native code.
- Docs: `docs/modding.md` (`8f5b40740`).

## Owner checks (drafts)
- Diamonds: in a multi-form boss fight, at your UI scale and at 4K, the diamonds have smooth edges and nothing
  else on the bar has moved.
- Part chips (devsave 110, the Yu Yevon battle): kill a Yu Pagoda. The number hangs under its chip and is the
  HP the pagoda had (5,000 on an untouched one), not the blow's amount; the boss's own number is unchanged.
- FINAL FORM reads a little crisper and is still soft.
- No eternal Auto-Life: off is the base game; on with "Allow cheat mods" a knocked-out member stays down
  unless Auto-Life comes from a spell or gear; on without it, one message per battle.

## Pictures (not committed; under `.scratch/endgame-battle-ui/`)
- Diamonds: item1/before-1920x1080.png, item1/after-1920x1080.png, item1/before-3840x2160.png,
  item1/after-3840x2160.png, item1/gems-8x.png, item1/bar-2.5x.png, item1/gem-mid-16x.png,
  item1/gem-right-16x.png (Yunalesca, devsave 100).
- Part chip, number under the chip: yy/sheets4/a-01.png to a-04.png (frames 612-627), yy/sheets4/b-00.png
  (630-636), yy/sheets4/full-0618.png; frames in yy/clip-pagoda4/ (596-660).
- Part chip, number inside the band (first anchor): yy/sheets3/hud-00.png to hud-02.png (frames 752-788),
  yy/sheets3/full-0752.png, yy/sheets3/full-0772.png; frames in yy/clip-pagoda3/.
- Before this lane (old rule, "-9,231"): yy/clip-pagoda/, yy/clip-pagoda2/. Yu Yevon runs: yy/sheets/, pics/.

## Leftovers
- The Yu Yevon effect (above).
- Grey ghost and Auto-Life knockout with the owner's save (above). The chip number was seen live in the
  Remastered look only; other multi-part bosses are covered by the tests (Braska's Final Aeon would not start
  headless from devsave 110).
- Clip mistake: a thinning script bug left clip-classic, clip-rem, clip-rem2x, clip-rem-gl and clip-rem-long
  with one frame each; the Yu Yevon findings rest on readings taken before that and on yy/sheets.
