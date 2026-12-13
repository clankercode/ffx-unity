land with follow-ups
reviewed head d0a42c804

# B272 battle-info review (Opus, high)

Implementer head was b12a961f5. The player for every live check below was built and synced from 2b6bda0d2. d0a42c804 only merges a docs-only ffxu-dev commit (a lane brief and BACKLOG lines), so the code is the same.

Verdict: items 1, 2 and 4 work and match the game. Item 3 (weapons on the switch portraits) does NOT work, and the lane's code cannot make it work: the game never loads weapon actors for members who start a battle in reserve. The staging code is harmless (0 B/frame, stages nothing when there is nothing). The real fix is a follow-up lane (see below). Landing is still worth it for 1, 2 and 4; item 3 must stay open on the owner list.

## Findings

1. **Item 3 not fixed (and the report says it is).** The implementer's own picture (`item3-reserve-weapons-*.png`) shows the four reserve portraits with no weapons. Live diagnostics on devsaves 58 and 51 list every actor: the held weapon actors (w0xx, Parent = holder slot) exist only for the three active members. The reserve slots have none, so `ShouldStageReserveGear` stages 0 and `BattlePortraits.DrawCell` has nothing to draw. The self-test passed only because it counted any portrait cell with a held draw, and the active party already has those. Fixed in the test (aad7b6c0d); the product gap is a follow-up.
2. **Self-test aim check raced the UI.** all-dev failed with `sensor=0x0 row=0x0` on the aim's first frame after the target search used up the 4 s window. Fixes: the grace is now timed from when the target list opens (e06ff94e0) and from the last aimed-target change, 2 s (9d0ca659b). Live at 21:9: one read of 0, then 0x80000 on both the pill and the row. The UI draws the status; it just needs a frame or two after the aim moves.
3. **Lane GC was not 0.** The limit fields were pushed into Lua every frame. They are now pushed only on change, with a test (543492e74). Mutation run: making `BattlerLimit` write every frame makes `BattleInfoFieldsAddNoAllocationsWhenOnlyTheHeadsMove` fail (1/1).
4. **API clash with B270 resolved.** Merged B270 (800852ea8). This lane's battler fields (`statuses`, `limit_bar`, `limit`, `limit_max`) moved to mod API 11: gating (API 1-10 mods see nothing new), `encounters` asks for api = 11, docs "API version 11" section, tests for API 10 vs 11.
5. **Item 1 checked against the game.** Statuses come from the battle actor's own fields:
   - the u16 flags;
   - the 13 duration bytes;
   - the second u16 flags (Threaten gated as the game does).

   They are packed into the FXBV record's u64 at +72 (record now 80 bytes, self-describing). Display mask: internal Scan/Eject/unused bits are dropped.
6. **Item 2 checked against the game.** `limit_bar` (flag 0x40) is the game's own limit-bar flag routine: battle active, alive, limit max > 0, both bar flags, drawn, and not the two excluded magic ids. Ordinary enemies: OD count 0 live. The aeon-duel save shows the bar on the aeon only.
7. **Item 4 checked live.** HP windows follow `OnScreen` (game drawn flag plus head/body segment in the viewport). At 16:9 and 21:9, a party-facing camera cut gives 0 leaked bars, and the tall enemy stays clamped at the top edge.
8. Self-test boss pick by HP and cost p95/p99 + GPU added (543492e74). Game names were removed from the lane's committed text.

## Fixes (commits)

- 543492e74: limit fields on change only (0 B/frame) + test; self-test boss by HP; cost p95/p99 + GPU; no game names
- e06ff94e0: aim grace from the target list opening
- 800852ea8: B270 merge, lane fields moved to API 11 (code, encounters mod, docs, tests)
- aad7b6c0d: reserve check needs a held weapon in every ready reserve cell
- 9d0ca659b: reserve check logs when the game loaded no reserve gear (diagnostic `DescribeReserveGear`), aim grace from the last target change
- 2b6bda0d2, d0a42c804: ffxu-dev merges (clean)

## Checks (on 2b6bda0d2)

- `tools/native.sh clippy` OK; `tools/native.sh test` 669 passed / 0 failed / 4 ignored (native rebuilt + installed)
- `tools/unity.sh check` OK
- `tools/unity.sh test EditMode "BattleInfo|Sensor|BattleUi|Modding|FollowPlacement|WeaponGroup|Portrait"` 294/294
- all-dev self-test (devsave 58, battle 34, mods + encounters) PASS at 1920x1080 and 2560x1080
- earlier on this review: encounters-hide PASS and enemy-od PASS at both sizes
- sweep `7 15 27`: 3/3 PASS, 3 exact map/update matches, median/worst 6.891/9.301
- mutation: 1/1 failed as expected
- privacy check clean before each commit

## Cost (x-left, --exclusive, devsave 51 battle 34, main = player loop work minus waits)

| run | main mean / p95 / p99 ms | GPU mean ms | GC B/frame |
|---|---|---|---|
| A1 no mods | 4.750 / 6.904 / 8.383 | 3.246 | 879 |
| B1 mods + encounters | 5.225 / 7.390 / 8.615 | 3.273 | 5753 |
| A2 no mods | 4.553 / 6.587 / 7.732 | 3.246 | 863 |
| B2 mods + encounters | 5.308 / 7.520 / 9.019 | 3.262 | 5768 |

- B−A is about +0.6 ms main and +4.9 KB/frame. That is the encounters mod's own 30 Hz Lua update, which predates this lane.
- This lane's part is 0 B/frame: the allocation test shows API 11 blocks equal API 10 blocks.
- GPU is flat.

## Pictures looked at

- Item 1 at 21:9, Remastered + Classic: fire-ward pill in the aim box; ward and Defend tags on the party rows.
- Item 1 at 16:9: the implementer's shot shows the same. My 16:9 shot landed after the aim moved to an enemy with no statuses (correctly empty).
- Item 2 at 16:9 + 21:9: hud, aim and classic.
- Item 4 at 16:9 + 21:9: on screen and hidden.
- Item 3 at both sizes and looks: no weapons on reserve portraits.
- Evidence is in `.scratch/battle-info/review/pics/` (not in git).

## Follow-ups

1. **Item 3, the real fix (new lane, native + Unity).** In battle, export the reserve members' equipped weapon/armour model ids. The menu party picker already reads them: `read_gear_model` over the save weapon records, u16 at +0xc. Then load and attach them in the switch portraits the way `PartyPickerStage.AssignGear` does, instead of waiting for game actors that never exist.
   - Check: a member swapped out mid-battle may keep the actors, which the current code might draw. Not verified.
2. The all-dev self-test's 16:9 aim shot can land on an enemy row. Hold the aim on the buffed member before the shot.
3. EditMode tests for the aim grace are not possible (live only); the all-dev self-test covers it.

## Owner checks

1. **Statuses while aiming.**
   - Where: any battle.
   - Try: put a ward/Protect/Shell/Haste on the party (or a break/poison on an enemy), then open a spell or item target list and move over party members and enemies.
   - Expect: coloured tags beside each target row, and full pills in the box above the menu, in both looks (F7), with or without Sensor.
2. **Enemy Overdrive gauge.**
   - Where: an aeon duel or a boss aeon fight.
   - Expect: the aeon's Overdrive gauge top left (or inside the encounters mod's window when that mod is on, never both), and in the aim box when aiming at it.
   - Also: ordinary fights show no enemy gauge.
3. **Weapons on the switch portraits: NOT FIXED YET.**
   - Members who start the battle in reserve still show no weapon in the switch list (bottom left). Leave this report open; follow-up 1.
4. **Encounters HP bars.**
   - Setup: turn on the bundled encounters mod (Settings › Mods) and fight with Sensor or Scan.
   - Expect: bars over enemies on screen (a tall enemy's bar stays inside the top edge). The bars vanish at once when the camera turns to the party or an enemy goes off screen or is hidden.
