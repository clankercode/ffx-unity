land with follow-ups
reviewed head 900a1bcfe

Seen live on x-left, with `--mods`: the Auto-Life clear in the final battle with the mod on (a player built on
x-left from d7bab2169); the diamonds on Yunalesca's bar at 1080p and 4K three ways, the lane's own pictures, a
player of 97ea8b63a and a player of this head; and this head's final battle at 1080p and 4K.
The two later players are
the d7bab2169 player with the managed DLLs of that head patched in (`FFXU_UNITY_PATCH_DLLS=1 tools/unity.sh
build linux64 --scripts-only`): dotnet over the generated projects, no Unity post-processing, no cargo; their
plug-in is the native of c1765a3e3, the lane's native with this review's fix. Not built by this review: the
native of the merged head (cargo is the batch land's). ffxu-dev has moved since this branch's last merge of it
(7783c6a60; the lead's later lands go in without this lane); the lead merges it in the batch land and runs the
filter after.

# Review of lane B580 endgame-battle-ui (glm54, high)

Lane head reviewed: f3b12ef4f (code e371f85f5 + REPORT), branch lane/endgame-battle-ui in
/data/projects/ffx-unity-wt/endgame-battle-ui. The fixes are commits on that branch. 4ea7c7b63 merged ffxu-dev
891519b40, which had taken API 55 (B575) after this lane took 54; d7891bf6e merges ffxu-dev 3eb89fe4d and
97ea8b63a merges ffxu-dev 78d13bc3c (LuaEval tests only, both); no file of this lane is in any of the three.

## Verdict

land with follow-ups. Twelve review commits after the lane's head, this report the thirteenth: six fixes
(cbb929ce2, 7943ef244, a0f510c56, c1765a3e3, 41a93a77c, 900a1bcfe), three merges (4ea7c7b63, d7891bf6e,
97ea8b63a), two test-only commits (d7bab2169, e74a7876e) and the provisional report (1166b695c). On 900a1bcfe
the Unity check, the filter check and the EditMode filter are green (688 run / 687 passed / 0 failed / 1
skipped); cargo test and clippy are green at the native of c1765a3e3. Do not land 97ea8b63a, the head of the
provisional report: 41a93a77c, a fix of this review's own, had stopped every anti-aliased outline of the mod HUD
drawing (no gem ring, no frame on the lit gem, no rim on the lozenge seat), and its fifteen tests stayed green.
900a1bcfe draws them again and has a test that is red on 97ea8b63a (108 of 214 triangles of the staged bar).
Seen on Yunalesca's bar from players of the lane's head, 97ea8b63a and this head ("Live checks", item 2). The
Auto-Life clear was seen live in the final battle with the mod on (item 1).

## Findings and fixes

### 1. The diamonds: hard fills, then outlines that stopped drawing (41a93a77c, 900a1bcfe; ModHudView.cs)

`OffsetConvexPoly(pts, n, dist, dst)` moves a convex polygon's edges out by a distance and gives the offset
corners. Two callers draw the gems with it:

- `AddAaConvexPoly`, a fill: the shape at full alpha, and a ring half a device pixel wide from full alpha to
  zero outside it.
- `AddAaPolyOutline`, an outline: a stroke of a given half-width with a half-pixel ramp on each side: four
  rings, A innermost to D outermost, three strips between them.

Three faults: two in the lane's code and one made by the first fix.

- Winding (the lane's). The sign of the offset came from `PolyArea2(pts, n) < 0f`, the wrong way round for the
  order the points are built in, so a positive distance shrank the polygon. The fill's rings are named for the
  right way round and the outline's for the wrong one. So in the lane's build the outlines were right and every
  fill was the grown polygon: half a device pixel too big, with a hard edge, drawn over a ring that faced away
  from the canvas (third point) and was never seen. Every anti-aliased fill the host drawing makes through
  this function had it.
- Miter length (the lane's). Each offset corner is the un-normalised sum of its two edge normals times a
  factor. The lane's factor moved every corner exactly 2 d whatever its angle, so each edge sat
  `2 d sin(half its interior angle)` from where it belongs: 1.41 d at a right angle, 1.25 d at the gem's sharp
  ends (top and bottom, 77 degrees) and 1.56 d at its blunt ends (left and right, 103 degrees). Corner to
  corner every ring measured 2.0 pt at 1x, uneven along each edge, and that measured value is what the lane's
  bound (2.05 pt) was written from. The correct widest pair is 1.60 pt at 1x.
- Fixed in 41a93a77c: the sign follows the winding, and each corner sits `d / sin(half its interior angle)` out
  (factor `2 d / |b|^2`, the usual miter). The clamps stay (distance at most a quarter of the shortest edge, a
  corner's move at most 3 d). The gem's ring is half a device pixel each side of every edge; corner to corner
  that is 3.20 half-pixels through its top and bottom points (the sharp ones) and 2.56 through its left and
  right points (the blunt ones), at every pixels-per-point.
- The outlines (a fault of this review's own, in 41a93a77c). The canvas draws a triangle in one winding only,
  the fill's. `AddAaRingStrip(inner, outer, ...)` and `AddAaStrokeRing` order their triangles from the winding
  of the first ring, which is right only while that ring lies inside the second. The outline kept its four old
  distances (A = the half-width plus half a pixel, as the innermost), which only worked while a positive
  distance shrank. With the sign corrected the four rings came out outermost first, every triangle of the
  three strips faced away, and nothing was drawn. A player of 97ea8b63a shows it on Yunalesca's bar at 1080p
  and at 4K: no ring on any of the 8 edges of each hollow gem and no frame on the lit one (0 of 8 edges on each
  of the three gems; the lane's build and this head: 8 of 8), the lit gem dimmer (its lit interior 52 px and
  peak 201, against 226), and the lozenge seat's rim gone. Part chips were not touched: they are plates
  (`ffxu.draw.plate`), drawn by `AddConvexPoly`, `AddPolyOutline` and `AddThreeStopPoly`, which call none of
  this. The fifteen tests of the file were green on 97ea8b63a: they check vertices, widths and tints, all of
  which were still right. My messages of that hour said "no part-chip rim"; that was wrong, the missing rim
  was the seat's.
- Fixed in 900a1bcfe. The four rings are A = half a device pixel inside the stroke, B = the stroke's inner
  edge, C = its outer edge and D = half a device pixel outside it. `AddAaRingStrip`'s comment says which way
  round a strip is seen. `EveryTriangleFacesTheWayTheFillDoes` (1080p and 4K) walks the staged bar's mesh in
  index order and fails on the first triangle wound against the fill: on 97ea8b63a 108 of 214 triangles face
  away, the first at (908.5,159.0) (909.3,159.0) (919.6,149.0) at 1080p and at (1818.1,318.0) (1818.5,318.0)
  (1839.5,298.8) at 4K.

Tests (ModHudAaDiamondTests, 7 before, 15 after 41a93a77c, 17 now; the lane's three other tests are untouched,
two were given true bounds in place of the measured one):

- `FillRingsFadeOutwardNotInward` (720p, 1080p, 4K): for every ring corner the zero-alpha vertex is farther
  from the gem's centre than its full-alpha partner.
- `RingSitsHalfADevicePixelFromEachEdgeOfTheGem` (three sizes): the fill corner and the ring corner are on
  opposite sides of the gem's edge and the worse of the two is within 0.02 pt of half a pixel.
- `ADiamondDrawAllocatesNothing` (1080p, 4K): one draw with gems, outlines and glow fans allocates nothing.
- `EveryTriangleFacesTheWayTheFillDoes` (1080p, 4K), new in 900a1bcfe: see above.
- The pair tests now measure each gem's own rings (widest at most 3.202 half-pixels + 0.02, narrowest at least
  2.561 - 0.02) instead of the widest pair in the whole mesh.
- Two more faults of this review's own in that file, both test-only:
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

### 5. ffxu-dev moved three times (4ea7c7b63, d7891bf6e, 97ea8b63a)

- 891519b40: six files conflicted, all on the API number or the docs' API sections. `ModManifest.CurrentApi` is
  55 with the comment naming 54 (B580) and 55 (B575); the tests that name the host's API say 55, including this
  lane's own `NoAutoLifeApi54Tests`; docs/modding.md keeps both sections, `## API version 54` then `## API
  version 55`.
- 3eb89fe4d: LuaEval tests only (growing-table loops held to 200 ms; a budget stop is not judged above 0.75 load
  per core) and the BACKLOG. No conflict.
- 78d13bc3c: LuaEval tests only (a budget stop is judged only on runs without a collection). No conflict.

## The prompt's five checks

1. Native. `clear_party_eternal_autolife` (native/ffx-unity-core/src/actor_hsv.rs) refuses outside a battle
   (`BTL_STATUS` zero), needs a non-zero actor table, walks the ally slots 0x00..=0x13 only (`BTL_FIRST_MONSTER`
   is 0x14), and skips any record the arena does not map in full. It writes two places and nothing else: the
   `+0x3b` mark (one byte, zero) and the two statuses-2 bytes at `+0x616`, and only where the mark was set, so
   Auto-Life from the spell, gear or an auto-ability keeps its bit. The export
   `ffxu_clear_party_eternal_autolife(ffxu_game *g) -> int32_t`, the Rust
   `extern "C" fn(*mut Game) -> i32`, and the C# `[DllImport ..., Cdecl, ExactSpelling] (IntPtr g) -> int` agree;
   an old plug-in without it is caught (`EntryPointNotFoundException`, asked once). Cargo test and clippy: green
   at the native of c1765a3e3 ("Checks run"); the native of the merged head is the batch land's. Live, in the
   final battle with the mod on ("Live checks", item 1), the party's grant is gone twenty probe steps after it
   was set.
2. API 54. `Api54Cheats` is installed only for `m.Manifest.Api >= 54` (ModHost.Api12.cs:124), so a mod on API 53
   or less sees nothing new. `ffxu.cheats.clear_eternal_autolife` goes through `CheatGate`: the manifest must
   declare `cheats`, the host must have cheats, and "Allow cheat mods" must be on; each refusal is one log line
   and one toast. docs/modding.md has `## API version 54`; `ModManifest.CurrentApi` is 55 after the merges (54
   before), with 54 named in its comment.
3. no-auto-life. `mod.toml` has `no_eternal_autolife = false` (off: the base game). The row reads "No eternal
   Auto-Life (Yu Yevon)"; the toast once per battle is "No eternal Auto-Life needs cheat mods on." The mod
   clears only the eternal grant (the `+0x3b` mark, item 1), and turning the row off mid-battle stops it (item 2
   of the fixes). Live, x-left, the final battle, the "on" copy of the mod beside the bundled one, Allow cheat
   mods on: the script's grant stood on the seven party records at probe step 81 and on none at step 101, and
   never came back in the 380 steps after ("Live checks", item 1).
4. boss-bars. Part chip: the three tests were red before the lane's fix with 63,552 / 59,582 / 9,999 where
   5,000 / 5,000 / 50 were expected, green after; a glm53-flash pass on the lane's pictures (its fixed player)
   read the number under its own chip and outside the band, one number per chip. Ring: half a device pixel each
   side at 720p, 1080p and 4K, and one diamond draw allocates nothing (finding 1); every triangle of the staged
   bar faces the canvas (the new test). Pictures, the same frame from three players ("Live checks", item 2): the
   lane's build and this head draw each gem's ring on all 8 edges at 1080p and at 4K, 97ea8b63a none; this
   head's ring is of nominal width (1.5 device px on the slanted edges at 1080p; the lane's 2.25 to 2.5) and its
   edges are anti-aliased; the gems sit where the lane's do. A part chip's rim is drawn, with hard edges as
   before: plates are not what this lane's anti-aliasing covers (item 2). Blur: `WatermarkFilterRatio`
   0.11 -> 0.088 (80%).
5. Tests: see "Fail-first" below. No assertion of the lane's was weakened.

## Checks run

- `tools/native.sh test linux` and `clippy`, x-boss before the joint-run-8 hold, at the native of c1765a3e3 (the
  lane's native + the fix): 28 test binaries, 1153 passed / 0 failed / 4 ignored, exit 0; clippy exit 0, clean.
  The native of the merged head (ffxu-dev's `msg_skip.rs` and header on top, no file in common) is not built by
  this review: cargo is the batch land's.
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`: exit 0 on d7bab2169, on d7891bf6e, on
  97ea8b63a and on 900a1bcfe.
- `tools/unity.sh check`: x-left on d7bab2169, exit 0, "FFXU compile ok"; x-boss on d7891bf6e, on e74a7876e,
  on 97ea8b63a and on 900a1bcfe, the same.
- EditMode, filter `BossBars|ModHudAaDiamond|NoAutoLife|Modding|AbilitiesUnlearn|CaptureFloat|ModdingToastFit`
  plus the guard `QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`:
  - 4ea7c7b63, x-left: 658 run / 647 passed / 10 failed / 1 skipped (the ten ring tests, on the helper fault of
    d7bab2169).
  - d7bab2169, x-left: 658 run / 657 passed / 0 failed / 1 skipped. The skip is
    `Api41EveryFieldResolvesByItsBattleMapWhenTheGameIsThere`.
  - d7891bf6e, x-boss, with `LuaEval` added: 686 run / 685 passed / 0 failed / 1 skipped.
  - e74a7876e, x-boss: `ModHudAaDiamond` plus the guard, 46 run / 46 passed / 0 failed / 0 skipped. Its parent
    d7891bf6e differs only in comments and message strings of that one test file.
  - 97ea8b63a, x-boss, with `LuaEval` added: 686 run / 685 passed / 0 failed / 1 skipped.
  - 900a1bcfe, x-boss, with `LuaEval` added: 688 run / 687 passed / 0 failed / 1 skipped (06:44:19 to 06:45:42).
- Player build, x-left, from the clean tree of d7bab2169: "FFXU build linux64: Succeeded (0 errors)".
- This head's player: `tools/unity.sh csproj` on x-boss (22 s; the worktree had no project-file stamp, its
  builds having run on x-left), then `FFXU_UNITY_PATCH_DLLS=1 tools/unity.sh build linux64 --scripts-only`
  (x-boss, 37 s: "Succeeded (scripts-only: 11 managed DLLs updated)"), synced to x-left in 5 s. The managed
  DLLs of 900a1bcfe in the d7bab2169 Mono player. Not a Unity player compile: no IL post-processing, and
  Burst's lists are the full build's. Enough for a picture.
- Player, x-left, after the hold, one run at a time, 0 exception lines in each player log read: the final battle
  as a bench with the mod on (05:45:55 to 05:47:41); two plain Yunalesca runs that stood in the Dome and
  reached no battle (05:47:49 to 05:51:42 and 05:51:50 to 05:56:23); the aspects self-test's Yunalesca battle
  without `--mods`, so without the bar, at 1920x1080 (06:13:12 to 06:14:05) and at 3840x2160 (06:14:05 to
  06:14:39); the same with `--mods` on a player of 97ea8b63a (06:19:07 to 06:19:34 and 06:19:34 to 06:20:28)
  and on this head's player (1080p asked 06:47:46, done 07:02:02; 4K 07:02:02 to 07:02:30), all PASS; and this
  head's player in the final battle (developer save 110, battle 82,0,8) with `--mods`: 1920x1080 07:33:06 to
  07:35:38, PASS; 3840x2160 07:35:38 to 07:41:13, PASS; 0 exception lines in both player logs.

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
- Diamonds, the outlines. The new test on 97ea8b63a's code (this review's 15 tests, the fix reversed by
  checking out that head's ModHudView.cs; the test file is this head's): 33 run / 31 passed / 2 failed / 0
  skipped (the two cases of the new test and the guard). "108 of 214 triangles of the staged bar face away from
  the canvas; the first at (908.5,159.0) (909.3,159.0) (919.6,149.0)" at 1080p, "the first at (1818.1,318.0)
  (1818.5,318.0) (1839.5,298.8)" at 4K. Green on 900a1bcfe (688 run, 0 failed).

## Live checks after the hold

1. The Auto-Life clear with the mod on. Developer save 110, `--bench=battle --battle=82,0,8 --bench-auto-battle
   --bench-seconds=90`, the "on" copy of the mod (the bundled main.lua with its setting on, API 54, `cheats`)
   beside the bundled one, `--allow-cheat-mods`. The probe `review-check-autolife.lua` reads each of the seven
   party records' `+0x3b` mark and `+0x616` word after every `ffxu.dev.wait(1)`: 480 steps, 8.5 s in the player.
   - Log: "ffx bench: battle"; `[mod no-auto-life] loaded No eternal Auto-Life 1.0.0 (mod API 54)` and the same
     line for `[mod no-auto-life-on]`; 0 exception lines in 1759. The bundled smart-autobattle mod was stopped at
     load again ("loading: over its 100 ms budget").
   - Step 1: all seven `0/0`. Step 81: all seven `1/512` (the script's grant: mark 1, statuses-2 word 0x200).
     Step 101: all seven `0/0`. Nothing changed after that to step 480: three readings in all. At the end Yu
     Yevon and the two pagodas were alive (`ffxu.state.enemies`).
   - So with the mod on the grant was gone twenty steps after the script set it, on all seven party records, by
     the native of cbb929ce2 (the mark read first). The walk stops at record 0x13: monsters start at 0x14 and
     were not read. The lane's bench read `1/200` on the same seven with the mod off, and with the mod on and
     the gate off. Why the grant stood those twenty steps was not looked into; nothing can be knocked out that
     early.
   - Not seen: a knockout with the option on (the probe stopped 8 s into the battle); the gate-off toast in a
     player (the tests cover it).
   - `--battle=F,G,N` alone starts no battle in a plain run: it picks the fight for a self-test or the bench. So
     the two starts under the hold stood in the field (64 s at 03:58 and two and a half minutes at 04:08, stopped
     by the hold) and this ran as a bench. The first start was also my fault twice: the "on" copy at the top
     level of the mods dir, which the host does not load, and the 10 s default budget.
2. The diamonds on Yunalesca's bar, the same frame from three players. Yunalesca, developer save 100, battle
   72,0,0, started by the aspects self-test (`--selftest-aspects --assume-focus --aspect-scene=battle
   --battle=72,0,0 --mods`: it loads the bundled boss-bars mod, holds the game at the battle's command menu and
   saves `battle-WxH.png`), at 1920x1080 and at 3840x2160. The three: the lane's own `item1/after-*.png`
   (e371f85f5's player), a player of 97ea8b63a (`pics/review-gems2/`) and a player of this head
   (`pics/review-ring/`); the four runs of this review PASS, 0 exception lines. Read by glm53-flash on equal
   pixel rectangles (crops x8 nearest and x8 bicubic, its measurements: `pics/review-gems-crops/pass4/`,
   `m4_report.txt`), and by my own pixel scripts (`p5_pixels.py` there; pass 3's on the fills).
   - Rings. All three gems, 1080p and 4K: the lane's build draws the ring on 8 of 8 edges of each hollow gem and
     the frame of the lit one; 97ea8b63a on 0 of 8 (no pixel of the rim colour along any edge); this head on
     8 of 8 again.
   - The lit gem. Its lit interior and its peak, 0 to 255. 1080p: this head 70 px and 223; the lane's 78 px and
     226; 97ea8b63a 52 px and 201. 4K: this head 250 px and 226.0; the lane's 265 px and 226.3.
   - The lozenge seat (the pill under the gems). Its rim (`ColRim`, `AddAaPolyOutline`) is drawn again: the top
     band of the rim is rows 182 to 183 at 1080p (the lane's 181 to 183), the bottom band rows 200 to 201; in
     97ea8b63a neither band is there. One difference of this head: on the bottom band the pixel under each gem's
     bottom tip is more purple ((144,128,190) at the middle gem's centre column, the rim's own (119,122,152)),
     where the ring's outer ramp reaches the band. New since 41a93a77c; the owner's eye (the owner check).
   - Width and edges. The hollow gem's ring is 1.50 device px wide on the slanted edges at 1080p (the lane's
     2.25 to 2.50) and 3.00 to 3.50 at 4K (the lane's 4.50 to 4.75): nominal now, the miters being right.
     Anti-aliased: along the middle gem's ring 12 of 24 rows end in a partial pixel (20 to 80% of the ring's
     colour) at 1080p, the lane's 15 of 24 (97ea8b63a has no ring to measure). The ramp is short, as designed:
     10 to 90% of the rim's colour within 0.47 to 0.77 device px outside the stroke and 1.03 to 1.08 px inside
     (the lane's 0.64 to 1.10). So the outlines are as soft as the lane's were, not softer. What became soft is
     the fills, which in the lane's build were hard and half a pixel too big: the gem's fill now passes to the
     background in a ramp of 1.5 to 2 device px (measured in pass 3 on the 41a93a77c build, whose fill code is
     this head's).
   - Nothing else moved. The lane's build against this head, 1080p: 0 pixels differ by more than 12 of 255
     outside the gem strip and the seat, and 0 inside the seat outside the gem strip. At 4K: 1127 such pixels,
     all in the decorations at the ends of the bar, mean difference 0.11 (97ea8b63a differs from the lane by
     1888 pixels there: noise between runs). The gems' centres are within 0.01 to 0.23 device px of the lane's.
   - Part chips (the final battle, developer save 110, battle 82,0,8; this head's player; its 4K
     picture is taken and not read). The two chips
     draw, 232 px apart (`HELPER_W` + `HELPER_GAP`), each with a steel rim of 2 rows above and below and its HP
     bar as a smooth vertical ramp. Their 45-degree ends are staircases: each row steps one pixel with rim, rim,
     dark line, rim and no value in between (rows 226 to 231 at the left chip's left end; `corner.py` and
     `map.py` in `pics/review-chip/`). So a part chip's rim is hard, as in the lane's build: plates are drawn
     with the hard primitives and this lane's anti-aliasing does not reach them (follow-up 12).
   - My first attempt was a plain run with `--battle=72,0,0` and a shot every 5 s: 42 shots in about four minutes
     each size, every one in the Dome at the save sphere, none in the battle. One kept per size
     (`pics/review-gems1080/s12.png`, `pics/review-gems4k/s12.png`), the rest deleted.
3. The merged native: `tools/native.sh build linux`, `test linux`, `clippy`, `install-unity linux` on x-boss,
   in the batch land.

Cleaned at the lead's word: the run folder on x-left (`tools/xleft.sh clean --all`: 3.8 GB at 06:06, then
after each later picture run, 399 to 411 MB a time) and the mod folder on x-boss; `/tmp/b580-gems` and `/tmp/b580-ring`.
Kept in `.scratch/endgame-battle-ui/`: `run3/` (the probe, its player log, the two plain runs' player logs),
`run4/` to `run6/` (the self-test runs' times and what they saved), `pics/review-gems2/` (97ea8b63a's two bar
pictures), `pics/review-ring/` (this head's two), `pics/review-chip/` and the crops and scripts in
`pics/review-gems-crops/pass3/` and `pass4/`. `.scratch/xleft/` holds 4.2 GB of the lane's own Yu Yevon clips
(`yyclip-*`), left for the lead's `wt.sh rm`.

## Follow-ups

1. Yu Yevon's join effect (the lane's REPORT): not reproduced in ten x-left runs. Owner check.
2. The plug-in in the worktree is not tracked: landing needs the lead's post-land native build, which is also
   the first cargo run of the merged native.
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
9. On the loaded box the bundled smart-autobattle mod was stopped at load in all three starts that loaded mods
   (the two under the hold and the bench after it): the known mod-load-budget flake.
10. The player allows one Lua eval 120 s at most, whatever budget `tools/lua.sh --budget` asks; a probe that
    must wait for a slow start cannot. A battle a plain run will not start is had as a bench.
11. docs/dev-tools.md could say plainly that `--battle=F,G,N` starts nothing by itself in a plain run (it picks
    the fight for a self-test or the bench: four plain starts here, on developer saves 110 and 100, stood in the
    field, and this review lost about half an hour to that); that an automated run loads no mods without
    `--mods` (two picture runs without the bar); and that a shared run on x-left waits behind every exclusive
    request with no line in its log (12.5 min here).
12. Part chips' rims are hard: the plates (`DrawInkPlate`, `DrawLightPlate`) use `AddConvexPoly`,
    `AddPolyOutline` and `AddThreeStopPoly`. `AddAaConvexPoly` and `AddAaPolyOutline` are there to use; that
    changes every plate on every bar, so it wants a look of its own.
13. No EditMode test draws the mod HUD: the fifteen vertex tests were green while nothing of the outlines
    reached the screen. A small software rasteriser over the canvas's mesh (the coverage of a few sample
    pixels) would have caught 41a93a77c; `EveryTriangleFacesTheWayTheFillDoes` covers that one fault only.
14. The gems' bottom tips tint one pixel of the seat's lower rim each ("Live checks", item 2).

## Owner check

- Diamonds: on Yunalesca's bar (developer save 100) each gem has its ring, the lit one its frame and the seat
  under them its rim, at each UI scale and at 4K; the gems' slanted edges are smooth. The rings are a little
  thinner than in the last build you saw (their nominal width; those were too wide). A pixel of the seat's
  lower rim under each gem's bottom tip takes a purple tint: worth a look.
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
- The joint-9 hold (about 04:10 to 05:42) held the two live items about 1 h 30 min.
- After the clear, x-left, one run at a time, no lock waits (a player run takes no editor lock): the probe
  05:45:55 to 05:47:41; the two plain runs 05:47:49 to 05:56:23; the player synced again 06:13:07 to 06:13:12
  and the two self-test runs to 06:14:39.
- 97ea8b63a on x-boss: check 06:01:29 to 06:02:37, EditMode 06:02:37 to 06:04:05. No lock waits.
- 900a1bcfe on x-boss, no lock waits: the new test's red run 06:42:20 to 06:43:08; check 06:43:57 to 06:44:19;
  EditMode 06:44:19 to 06:45:42; `csproj` 06:46:42 to 06:47:04 (a first patch build was refused at 06:46:13 for
  want of the project-file stamp); the scripts-only patch build 06:47:04 to 06:47:41; the sync to 06:47:46.
- x-left's GPU lock: this head's 1080p ring picture was asked at 06:47:46 and done at 07:02:02, about 12.5 min
  of it behind other lanes' exclusive runs, with no line in the log; 4K 07:02:02 to 07:02:30.
- Reading the three builds' pictures (glm53-flash): 07:04 to 07:32; my own pixel scripts in the meantime. The
  final battle's pictures: 1080p 07:33:06 to 07:35:38; 4K 07:35:38 to 07:41:13.
  The run folder was cleaned at 07:41 (399 MB); no player of this review is left on x-left.
