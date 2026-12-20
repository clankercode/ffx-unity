land with follow-ups
reviewed head e74a7876e

Provisional, from the code, the tests and the static checks alone. The live items are pending after the hold: the
hidden run (the Auto-Life clear with the mod on), a picture of the fixed gem ring, and the merged native under
cargo.

# Review of lane B580 endgame-battle-ui (glm54, high)

Lane head reviewed: f3b12ef4f (code e371f85f5 + REPORT), branch lane/endgame-battle-ui in
/data/projects/ffx-unity-wt/endgame-battle-ui. The fixes are commits on that branch. 4ea7c7b63 merged ffxu-dev
891519b40, which had taken API 55 (B575) after this lane took 54; d7891bf6e merges ffxu-dev 3eb89fe4d (two
LuaEval test commits and a BACKLOG line, no file of this lane).

## Verdict

land with follow-ups, provisional. Nine review commits after the lane's head: five fixes (cbb929ce2, 7943ef244,
a0f510c56, c1765a3e3, 41a93a77c), two merges (4ea7c7b63, d7891bf6e) and two test-only commits (d7bab2169,
e74a7876e). On e74a7876e every gate that can run under the hold is green. Not yet seen live: the clear in a
running player with this review's fixes, the corrected ring in a picture, and the merged native built.

## Findings and fixes

### 1. The anti-aliased diamonds were not anti-aliased (41a93a77c, ModHudView.cs)

`OffsetConvexPoly` offsets a convex polygon's edges by a distance to give a shrunk copy; the gem's fill is the
full-size polygon and a coverage ring between it and the shrunk copy, full alpha on the inside and zero on the
outside. Two faults, neither visible to the lane's tests:

- Winding. The sign of the offset came from `PolyArea2(pts, n) < 0f`, the wrong way round for the order the
  points are built in, so a positive distance grew the polygon. The "shrunk" copy was the grown one: the fill
  was drawn half a device pixel too big with a hard edge, and the ring (full alpha on the grown copy, zero on
  the real shape) lay over the fill and was never seen. Every anti-aliased fill the host drawing makes through
  this function had it.
- Miter length. Each offset corner is the un-normalised sum of its two edge normals times a factor. The lane's
  factor moved every corner exactly 2 d whatever its angle, so each edge sat `2 d sin(half its interior angle)`
  from where it belongs: 1.41 d at a right angle, 1.25 d at the gem's sharp ends (top and bottom, 77 degrees)
  and 1.56 d at its blunt ends (left and right, 103 degrees). Corner to corner every ring measured 2.0 pt at 1x,
  uneven along each edge, and that measured value is what the lane's bound (2.05 pt) was written from. The
  correct widest pair is 1.60 pt at 1x.
- Fixed: the sign follows the winding, and each corner sits `d / sin(half its interior angle)` out (factor
  `2 d / |b|^2`, the usual miter). The clamps stay (distance at most a quarter of the shortest edge, a corner's
  move at most 3 d). Now the gem's ring is half a device pixel each side of every edge; corner to corner that is
  3.20 half-pixels through its top and bottom points (the sharp ones) and 2.56 through its left and right points
  (the blunt ones), at every pixels-per-point.

Tests (ModHudAaDiamondTests, 7 before, 15 now; the lane's three other tests are untouched, two were given true
bounds in place of the measured one):

- `FillRingsFadeOutwardNotInward` (720p, 1080p, 4K): for every ring corner the zero-alpha vertex is farther
  from the gem's centre than its full-alpha partner.
- `RingSitsHalfADevicePixelFromEachEdgeOfTheGem` (three sizes): the fill corner and the ring corner are on
  opposite sides of the gem's edge and the worse of the two is within 0.02 pt of half a pixel.
- `ADiamondDrawAllocatesNothing` (1080p, 4K): one draw with gems, outlines and glow fans allocates nothing.
- The pair tests now measure each gem's own rings (widest at most 3.202 half-pixels + 0.02, narrowest at least
  2.561 - 0.02) instead of the widest pair in the whole mesh.
- Two faults of this review's own in that file, both test-only:
  - d7bab2169. The ten ring tests went into 41a93a77c without a run (the editor was on hold) and were red on
    their first run, 658 / 647 / 10 / 1. `GemRingOf` counted the mesh's vertices, which are listed once per
    index (a plain gem is 18 full-alpha entries and 12 transparent ones), not its corners. It takes each corner
    once now; no assertion changed.
  - e74a7876e. The comments and messages called the gem's left and right points the corners with the 1.60 miter
    and the widest pair. The numbers, the constants and the assertions were right; the words now name the sharp
    top and bottom corners for the widest pair and the blunt left and right ones for the narrowest.

### 2. no-auto-life stopped asking after its first refusal (7943ef244)

With Allow cheat mods off the mod said so once per battle and then latched: it stopped asking for the rest of
that battle. The Yu Yevon battle is the only one the option is for, so a player who turned the switch on after
that toast had a dead end until the next battle. Now only the toast and its log line latch; the gate is read on
every update, so the switch applies from the next update, and turning the row off mid-battle stops the clears
(both tested). When the game itself refuses an ask with the gate on, the mod no longer adds its "needs cheat mods
on" toast beside the host's refusal, which names the real reason. docs/modding.md follows the mod.

### 3. The clear copied every actor record on every ask (cbb929ce2)

The mod asks on every update while the option is on, and after the first clear no actor holds the grant. Each
ask still copied all 20 actor records (20 vectors of 3,984 bytes) to find nothing to clear. The one-byte mark is
read first now; a record is copied only where the mark is set, so an ask that changes nothing allocates nothing.

### 4. Small: constants and a docs line (c1765a3e3, a0f510c56)

- boss-bars: a part chip's kill number repeated 232 and 206 where sync_helpers had width 220 and gap 12, so a
  chip width change would have moved the chips and not their numbers. Both read the named constants now. No
  behaviour change.
- docs/modding.md: the row for `ffxu.draw.float` said y counts up from the group's bottom edge; it counts down
  from the top edge, which is why a part chip's kill number sits under its chip at y = 76.

### 5. ffxu-dev moved twice (4ea7c7b63, d7891bf6e)

- 891519b40: six files conflicted, all on the API number or the docs' API sections. `ModManifest.CurrentApi` is
  55 with the comment naming 54 (B580) and 55 (B575); the tests that name the host's API say 55, including this
  lane's own `NoAutoLifeApi54Tests`; docs/modding.md keeps both sections, `## API version 54` then `## API
  version 55`.
- 3eb89fe4d: LuaEval tests only (growing-table loops held to 200 ms; a budget stop is not judged above 0.75 load
  per core) and the BACKLOG. No conflict.

## The prompt's five checks

1. Native. `clear_party_eternal_autolife` (native/ffx-unity-core/src/actor_hsv.rs) refuses outside a battle
   (`BTL_STATUS` zero), needs a non-zero actor table, walks allies 0x00..=0x13 only, and skips any record the
   arena does not map in full. It writes two places and nothing else: the `+0x3b` mark (one byte, zero) and the
   two statuses-2 bytes at `+0x616`, and only where the mark was set, so Auto-Life from the spell, gear or an
   auto-ability keeps its bit. The export `ffxu_clear_party_eternal_autolife(ffxu_game *g) -> int32_t`, the Rust
   `extern "C" fn(*mut Game) -> i32`, and the C# `[DllImport ..., Cdecl, ExactSpelling] (IntPtr g) -> int` agree;
   an old plug-in without it is caught (`EntryPointNotFoundException`, asked once). Cargo test and clippy: green
   at the native of c1765a3e3 (below); the merged native is pending after the hold.
2. API 54. `Api54Cheats` is installed only for `m.Manifest.Api >= 54` (ModHost.Api12.cs:124), so a mod on API 53
   or less sees nothing new. `ffxu.cheats.clear_eternal_autolife` goes through `CheatGate`: the manifest must
   declare `cheats`, the host must have cheats, and "Allow cheat mods" must be on; each refusal is one log line
   and one toast. docs/modding.md has `## API version 54`; `ModManifest.CurrentApi` is 55 after the merges (54
   before), with 54 named in its comment.
3. no-auto-life. `mod.toml` has `no_eternal_autolife = false` (off: the base game). The row reads "No eternal
   Auto-Life (Yu Yevon)"; the toast once per battle is "No eternal Auto-Life needs cheat mods on." The mod
   clears only the eternal grant (the `+0x3b` mark, item 1), and turning the row off mid-battle stops it (item 2
   of the fixes). Live: pending after the hold.
4. boss-bars. Part chip: the three tests were red before the lane's fix with 63,552 / 59,582 / 9,999 where
   5,000 / 5,000 / 50 were expected, green after; a glm53-flash pass on the lane's pictures (its fixed player)
   read the number under its own chip and outside the band, one number per chip. Ring: half a device pixel each
   side at 720p, 1080p and 4K, and one diamond draw allocates nothing (item 1); the same pass on the lane's
   before and after pictures at 1080p and 4K could not resolve the ring at all (before and after look alike;
   the 16x crops are nearest-neighbour), which fits the finding that the lane's ring was never seen. A picture
   of the fixed ring is pending after the hold. Blur: `WatermarkFilterRatio` 0.11 -> 0.088 (80%).
5. Tests: see "Fail-first" below. No assertion of the lane's was weakened.

## Checks run

- `tools/native.sh test linux` and `clippy`, x-boss before the joint-run-8 hold, at the native of c1765a3e3 (the
  lane's native + the fix): 28 test binaries, 1153 passed / 0 failed / 4 ignored, exit 0; clippy exit 0, clean.
  The native of the merged head (ffxu-dev's `msg_skip.rs` and header on top, no file in common) was not built:
  cargo is on hold on x-boss and x-left has none. Pending after the hold.
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`: exit 0 on d7bab2169 and on d7891bf6e.
- `tools/unity.sh check`: x-left on d7bab2169, exit 0, "FFXU compile ok"; x-boss on d7891bf6e and on e74a7876e,
  the same.
- EditMode, filter `BossBars|ModHudAaDiamond|NoAutoLife|Modding|AbilitiesUnlearn|CaptureFloat|ModdingToastFit`
  plus the guard `QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`:
  - 4ea7c7b63, x-left: 658 run / 647 passed / 10 failed / 1 skipped (the ten ring tests, on the helper fault of
    d7bab2169).
  - d7bab2169, x-left: 658 run / 657 passed / 0 failed / 1 skipped. The skip is
    `Api41EveryFieldResolvesByItsBattleMapWhenTheGameIsThere`.
  - d7891bf6e, x-boss, with `LuaEval` added: 686 run / 685 passed / 0 failed / 1 skipped.
  - e74a7876e, x-boss: `ModHudAaDiamond` plus the guard, 46 run / 46 passed / 0 failed / 0 skipped. Its parent
    d7891bf6e differs only in comments and message strings of that one test file.
- Player build, x-left, from the clean tree of d7bab2169: "FFXU build linux64: Succeeded (0 errors)".
- Player: pending after the hold. Two starts, neither reached the battle (below).

## Fail-first (each fix switched off, run, restored; the tree is byte-identical afterwards)

- Part-chip number. The lane's three part-chip tests against boss-bars before the lane's fix (e0b190f4a):
  77 run / 68 passed / 9 failed / 0 skipped in the whole run; red with "not the 63,552 blow that was the boss's
  number" (expected 5,000), "59,582 is the boss's number" (expected 5,000) and "a part chip shows the HP the
  part had, not the blow" (expected 50, was 9,999).
- Diamonds, winding. The lane's code as it was, with this review's tests: 8 run / 3 passed / 5 failed / 0 skipped.
  Direction: "a transparent ring vertex of the fill RGBA(11, 14, 24, 255) lies 5.50 pt from the centre, its
  full-alpha partner 7.50 pt: the ring fades inward". Pairs 2.000 / 1.000 / 0.667 pt at 1x / 2x / 3x. (That run
  used an earlier draft of the pair bound, 0.9 pt at 1x, which a later look at the geometry corrected to 1.62;
  it shows the tests go red, not those bounds.) With the host drawing before the lane's fix (c7c59cbb5) the
  same run gives six diamond tests red with "no coverage ring" (0 pairs).
- Diamonds, the whole fix reversed (sign and miter), the 15 tests as committed: 46 run / 36 passed / 10 failed /
  0 skipped. Direction: 1080p 5.50 pt against 7.50 pt, 720p 3.33 against 5.33, 4K 12.50 against 13.50 ("the
  ring fades inward"). Pairs 2.000 / 1.000 / 0.667 pt at 1x / 2x / 3x against bounds 1.621 / 0.821 / 0.554.
  Edge: "a corner sits up to 0.281 pt off half a device pixel (0.50 pt)" at 1x, 0.140 pt (0.25 pt) at 2x.
- Diamonds, only the miter line reversed, tests kept: 46 run / 39 passed / 7 failed / 0 skipped. The four pair
  tests and the three edge tests are red with the same numbers; direction, allocation and the lane's three tests
  stay green.

## Pending after the hold

1. The hidden run: the Auto-Life clear with the mod on (developer save 110, the final battle, Allow cheat mods
   on). Two starts on x-left, neither reached the battle; this review started no other player.
   - 03:58, my fault twice: the "on" copy of the mod lay at the top level of the mods dir, which the host does
     not load (one mod per folder), and the probe ran on the 10 s default budget. The log shows only the
     bundled mod, which is off. Its script stopped it after 64 s; a black picture.
   - 04:08: the copy loaded (`[mod no-auto-life-on] loaded No eternal Auto-Life 1.0.0 (mod API 54)` beside
     the bundled one) and the player stood in `/map/sins/sins09/` with control, but no battle started: the
     probe's wait ran out at 120 s (the player allows one eval 120 s at most; 300 s were asked) and the lead's
     hold stopped the run at about 04:10:40, two and a half minutes in. So `--battle=82,0,8` alone started no
     battle in the two minutes the player stood in the field, on a box at load 19 to 25. 0 exception lines;
     three 1280x720 pictures taken at 04:10:19 to 04:10:24 and not read (the log shows the field and no
     battle, so no HUD evidence), in `.scratch/endgame-battle-ui/run2/`.
   - The lane's own live check ran as a bench (`--bench battle` on the same save: "ffx bench: battle" in its
     log) and read `0:0/0` to `6:0/0` for the seven actors with the mod on, before this review's fixes. This
     review has not repeated it.
   - To finish: start from the lane's bench command with the mod folder
     `/data/shared/ffxu-runs/endgame-battle-ui/review-mod-on/no-auto-life-on` (in place on x-boss and x-left)
     and `--allow-cheat-mods`, then `.scratch/endgame-battle-ui/review-check-autolife.lua` (each actor's
     `+0x3b` mark and `+0x616` word on 480 battle frames, each step guarded). Expected with the mod on: the
     party's marks 0. Whether `--battle=F,G,N` starts a battle in a plain run is open: it did not in the one
     plain start here.
2. A picture of the fixed ring (41a93a77c): Yunalesca, developer save 100, battle 72,0,0, 1080p and 4K, read
   by glm53-flash against the lane's `item1/after-1920x1080.png` and `after-3840x2160.png` (its player, ring
   unfixed), with crops magnified smoothly, not nearest-neighbour. `.scratch/endgame-battle-ui/review-gems.sh`
   holds the run; it never started.
3. The merged native: `tools/native.sh build linux`, `test linux`, `clippy`, `install-unity linux` on x-boss.

Left in place for those: the run folder `/data/shared/ffxu-runs/endgame-battle-ui` on x-left (the player built
at d7bab2169, the mod folder, two run folders) and the mod folder on x-boss.

## Follow-ups

1. Yu Yevon's join effect (the lane's REPORT): not reproduced in ten x-left runs. Owner check.
2. The plug-in in the worktree is not tracked: landing needs the lead's post-land native build, which is also
   the first cargo run of the merged native (pending above).
3. `MitersStayWithinShapeBoxPlusHalfPixel` only checks that the ring is finite and inside the shape's box plus
   half a pixel; it passed on the broken code and can go.
4. The miter clamp (a corner moves at most 3 d) thins the ring at a corner sharper than 39 degrees (a turn over
   141); a bevel would keep the width. Not on screen today: the gem's corners are 77 and 103 degrees.
5. The FINAL FORM blur change (0.11 -> 0.088) has no picture of this review's own.
6. A KO with the option on, and the grey damage ghost with the owner's save, were not seen live by this review.
7. A grant already cleared is not restored when the row is turned off mid-battle; it comes back with the next
   battle's grant.
8. x-left's editor host lock is not first-in-first-out: one run here waited 3 h 09 min behind twenty jobs that
   asked after it.
9. On the loaded box the bundled smart-autobattle mod was stopped at load in both starts ("loading: over its
   100 ms budget"): the known mod-load-budget flake.
10. The player allows one Lua eval 120 s at most, whatever budget `tools/lua.sh --budget` asks; a probe that
    must wait for a slow battle cannot.

## Owner check

- Diamonds: on Yunalesca's bar (developer save 100) the gems' slanted edges are smooth at each UI scale and at
  4K, the same size and place as before; nothing else on the bar moved.
- Part chip (developer save 110, the final battle): kill a Yu Pagoda. The number under its chip is the HP it
  had (5,000 on an untouched one); the boss's own number is unchanged and none of it sits in the boss band.
- FINAL FORM reads a little crisper and is still soft.
- No eternal Auto-Life (Settings > Mods): off is the base game. On with Allow cheat mods on, a knocked-out
  member stays down; on without it, one message per battle; switching Allow cheat mods mid-battle applies from
  the next update; switching the row off stops the clears.
- Yu Yevon's join effect: does it show?

## Waits

All times AEDT, 2026-12-20/21; x-left's editor host lock is not first-in-first-out.

- R1 (`ModHudAaDiamond`, the lane's code with the review's direction test): asked 22:01:41, done 23:15:30
  (74 min, about 4 of them the run).
- R2 (`ModHudAaDiamond|BossBars`, the lane's fixes reverted): asked 23:15:30, done 02:24:43 (3 h 09 min, about
  5 of them the run; twenty jobs that asked after it ran first).
- EditMode gate on 4ea7c7b63: asked 02:28:01, ran 02:35-02:38. On d7bab2169: asked 02:42:37, done 02:48:49.
- check, R3a, R3b and the player build, one job at a time: asked 02:49:21; check done 02:51:24, R3a 02:59:43,
  R3b 03:01:07, the build 03:57:09 (56 min, most of it lock waits).
- Player starts: 03:58:36 to 03:59:40, and 04:08:11 to about 04:10:40 (stopped by the hold).
- x-boss, light gates under the joint-9 hold (CPUQuota 400%, the lead's lock): d7891bf6e check 04:14:17 to
  04:15:25 and EditMode 04:15:25 to 04:16:42; e74a7876e check 04:17:47 to 04:18:20 and EditMode 04:18:20 to
  04:18:57. No lock waits.
