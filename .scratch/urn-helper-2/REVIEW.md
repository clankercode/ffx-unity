land with follow-ups
reviewed head 31856ae1a

# B522 urn-helper-2: review and fixes

The lane's head was 66458e990 (ready 925a18902; merge-base ffxu-dev 5ccf89341, no merge needed). Three fix
commits sit on top of it; every check below ran on the code head 31856ae1a.

## Verdict

The rule is right, but the lane's build could badge the wrong urn: the native `hit_mask` read was broken, so
slot 24 (a good urn on four picks in five) was never badged and the copies' bits overlapped. That is fixed in
native, red then green. Two more things were fixed before landing: the TARGET badge's poll ran Lua on every
game update of the whole game (147 GC blocks per update in a fight, 22 everywhere else) while README and docs
said it allocates nothing, and a latent host bug from B62 kept a removed handler's slot alive. What is left is
small and listed under Follow-ups.

## Findings

1. Important, native: `hit_mask` was read from the wrong worker. Fixed in eea6d46e0.
   Each urn's hit latch lives in one of its two workers: m202 worker1 `v4` at storage3+0x10 (private area 0x1c
   long) and m255 worker0 `v8` at storage3+0xc (private area 0x18 long). The other worker of each urn has a
   private area of length 0, and the `+0xb8` slice pointer it was read through belongs to the next worker, or
   points past the area for the last one. So the old read answered 16 at every battle start: the lane's own
   live logs go 16, 17, 19, 23. No test caught it, because the fake in the native test gave every worker a
   private area. With bit 4 always set, slot 24 counted as already hit and was never badged, and two copies
   could set each other's bit. A latch is now read only when the worker's header says its own private area
   holds it. Test: `read_builds_hit_mask_from_worker_latches`, on a fake with the real layout.

2. Important, cost and an untrue claim: the TARGET badge's poll. Fixed in 31856ae1a.
   The lane registered an `update` handler for the mod's whole life and scanned the enemy list on every call.
   README and docs/modding.md said it "allocates nothing"; nothing had been measured. Now the handler exists
   only inside an urn battle this build can read and reads five fixed rows. Measured in GC blocks (managed
   allocations, `Allocations.Least`) per 10 updates:

   | Where | Lane | Now |
   | --- | --- | --- |
   | A mod with an empty `update` handler (the host's own cost) | - | 50 |
   | Urn battle, cursor on no urn | 1470 | 280 |
   | Urn battle, cursor on an urn | - | 260 |
   | Any other battle | 1370 | 0 |
   | The field | 220 | 0 |
   | After the fight | - | 0 |

   So 0 outside urn battles and about 23 GC blocks per update inside. A Lua poll can never be free on this
   host: `DynValue` is a class, so every value a table read makes is a heap object. Zero needs an event for
   the cursor, which the API does not have (follow-up 1). No stale badge: it is dropped when the cursor leaves
   every urn, the poll is removed on `battle_end`, and it reads the battle flag first, so a fight that ends
   without its event still drops it. Nothing is drawn when no urn is targeted.

3. Important, host (latent since B62): `ffxu.off` from another event's handler. Fixed in b4b72a071.
   `Off` nulls the slot and sets the mod's `HandlersDirty` flag, but the flag is the mod's, not the list's:
   the next dispatch of any other event reset it, and the null stayed in this event's list for good.
   `Handles(update)` then answered true for life, and the host pushed the state to the mod on every update
   with no handler to call. The lane never hit it (it removes no handler); my first version of the poll did:
   removing itself from `battle_end` left exactly this hole, seen as a failing test. Each dispatch now also
   drops the empty slots it steps over (`ModHost.DropEmptied`). Regression test:
   `AHandlerRemovedFromAnotherEventsHandlerIsDroppedOnTheNextDispatch`.

4. Minor: a mod switched on mid-fight drew nothing until its next event (the chunk only registered handlers).
   Fixed in 31856ae1a: the chunk refreshes once at load; the host pushes the state before it runs.

5. Minor: one 153-character line in `is_hit`; simplified.

6. The rule: right as a function of pick, hit_mask and the living urns. Checked against a fresh disassembly
   of m202 worker1 e2/e3 and m255 e3: the pick is `Random16() % 5`, rolled once (v3 latch); the trap is slot
   20+pick; a hit urn is always Wrong!; any other first hit is a prize 75 times in 100. Mask cases: pick 4,
   mask 0 gives slot 20 with one badge; pick 4, mask 17 gives 21; 29 gives 21; 31 gives nothing; pick 3,
   mask 7 gives 24; pick 4, mask 7 gives 23; mask 16 alone gives 20. The trap is never badged. Restart: the
   mask is 0 again and the badge follows the new pick (live). Mid-fight load: both badges at once (test).
   Other fights: Evrae's airship fight, Evrae Altana and the field draw nothing of this mod and register no
   update handler (test); the scene gate keeps Evrae's m255 out.
   Known limit, documented by the lane and kept: before m202 rolls, the pick memory holds the old battle's
   value (0 after a load) and the badge follows it; the game's own hit scripts read that same memory. In the
   live log the roll landed before the first attack in all three fights.

7. Mod API: only what it declares (api = 46): `ffxu.on` and `ffxu.off` (1), `enemies` (2), `targeted` (14),
   badges (20), `magic_urn` (46). The sandbox uses `ffxu.*`, `math`, `string.format`, `type` and `ipairs`,
   nothing else. A host below 46 skips the mod with a reason and no error: read in the loader, not run.

8. Tests are real guards (red evidence under Checks). The native test fails on the old read, the host test
   fails on the old host, and against the old ffxu-dev `main.lua` the walk test, the TARGET test and the
   allocation test all fail. Not run red: the mid-fight load test (its red is plain from the old chunk, which
   registered handlers only).

9. Hygiene: `git ls-files .scratch/urn-helper-2` listed REPORT.md only (this file is added last). No game
   text or bytes in the fixtures, no version pins.

## Fixes

- eea6d46e0, native: the hit latch is read from the worker that owns it; fake with the real layout; new test
  that a foreign worker's latch is never read.
- b4b72a071, host: each dispatch drops the slots `ffxu.off` emptied from another event's handler; regression
  test in ModdingTests; a short paragraph in docs/modding.md.
- 31856ae1a, mod: the TARGET poll only inside an urn battle, five fixed reads, badges drawn at load; mod.toml
  1.1.0; README and docs/modding.md say what was measured; MagicUrnTests cover the walk on every mask case,
  the handler's life, Evrae and the field, the mid-fight load, and a cost bound (at most baseline + 250 GC
  blocks per 10 updates in the fight).

## Checks

- Native, `magic_urn` only, with the new check disabled: `test result: FAILED. 4 passed; 2 failed`
  ("no urn hit: no bit, whatever lies past the area: left: 16 right: 0"; "slots 20 and 22 already hit:
  left: 7 right: 5"). With it: `6 passed; 0 failed`.
- Clippy: Finished, no warnings. `native.sh build linux` and `install-unity linux`: ok.
- Full native tests (`tools/native.sh test linux`): 28 test binaries, 1081 passed, 0 failed, 4 ignored.
- `tools/unity.sh check`: "FFXU compile ok".
- `python3 -I tools/check-test-filter.py`: ok; `MagicUrn|Modding|BossBars|QuitCodes|SelfTestRetapGuard|`
  `FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests` selects both changed test classes.
- EditMode with that filter: 395 tests, 395 passed, 0 failed, 0 skipped (`.scratch/unity-EditMode.jOauok0V.xml`).
  The file's root result is `Failed(Child)` for one reason outside this lane: the `RealDataIsolation`
  fixture's TearDown was inconclusive, "the real data folder changed while a live FFXU player was active on
  it". That player was not started by this review (seen in a run at 02:4x, before my own run at 03:10). The
  post-land full run will show the same while that player is open.
- Narrow EditMode (`MagicUrn` plus the two `ffxu.off` tests): 9/9.
- Red runs: native 4 passed, 2 failed (above). Host: 4 tests failed on "the fight is over: no update handler:
  Expected: False But was: True" before the host fix. Old `main.lua` under the new tests: 6 tests, 3 failed
  (walk: "slot 20 spent: lowest un-hit copy 21 is right: Expected: not null But was: null"; TARGET;
  allocation at 50 / 1470 / 1370 / 220). My first poll, a live enemy-list scan, cost 730 per 10 updates;
  the fixed reads cost 280.
- Player build: "FFXU build linux64: Succeeded (0 errors)".
- Live, one hidden run on x-boss with that build and developer saves only
  (`--devsave=109 --party=01000405ff020306 --battle=63,0,6 --selftest-battle-info=urn-hit --urn-hit-attack
  --mods --allow-cheat-mods --battle-info-enable-mods=magic-urn-helper`): exit 0 in 79 s, log-scan 0
  exception or error lines. The 4-hit harness passes:
  `ffx selftest battle-info: PASS urn-hit PASS (hits=4 slots=20,21,20,21 pick=2 mask=0x3 nextBadge=23)`.
  The log (`.scratch/xleft/20261218-031001-3552198.log`) shows the fixes live:
  - `hit_mask 0` at the start of each of the three fights (the lane's logs started at 16), then 1 after the
    hit on slot 20, 2, 3: one bit per hit urn.
  - RIGHT badge: pick 4 gives slot 20, then 21 after the hit; pick 2 with slots 20 and 21 hit (mask 3) gives
    slot 23, skipping the trap 22.
  - TARGET badge follows the cursor: targeted 20 gives targetBadge 20, targeted 21 gives 21, none gives none.
  - After the last fight: `rightBadge=-1 targetBadge=-1`.
- Privacy check: clean on every commit.
- Lock waits: the chains queued in the shared build lock, 750 s on the native green run and 27 min for the
  last round; logged in `.scratch/build-waits/waits.log`.
- Boxes cleaned at the end (x-boss and x-left run folders and players); no background job left.

## Implementer quality

Good: the rule was taken from the game's own scripts with line references, and it holds up against a fresh
disassembly. The report is honest about what was not run. Hygiene is clean. The EditMode tests and the live
harness are real guards, and the two-formation gate with "never guess" is the right shape.

Bad: its own live logs showed `hit_mask 16` at every battle start, a set bit before any hit, and it shipped
it. The native read and its fake were written in the same batch, so the fake agreed with the bug; a fake is
not evidence unless its layout is checked against the real one. The poll was permanent and per update, with
an "allocates nothing" claim that had never been measured (147 GC blocks per update in a fight, 22 on every
update everywhere else). Nothing was drawn when the mod was switched on mid-fight.

## Follow-ups

1. A cursor event in the mod API (`target_changed`, or the targeted flag on an existing event) would make the
   TARGET badge pure event and remove the last per-update Lua of this mod (about 23 GC blocks per update
   inside the fight).
2. `ModHost.Handles` answers true for one dispatch after a cross-event `ffxu.off` (documented in
   docs/modding.md). Harmless for every current mod; a per-list flag would close it.
3. Optional, the owner's call: a `rolled` flag in the native `magic_urn` read (m202 worker1's v3 latch), so
   the mod shows nothing until the pick is real. Today the badge follows the same memory the game judges by.
4. The full EditMode suite was not run here: ModHost.cs is shared code, so the lead's post-land batch run
   covers it.
5. Harness nit: after a fight restarts, the urn-hit harness keeps the target it planned under the old pick
   (hit 2 in my run went to slot 21, the trap under the new pick 1). PASS does not depend on it.
6. The `RealDataIsolation` TearDown goes inconclusive whenever a player is live on the real data folder.

## Not verified

- Pixels. I opened no screenshot; the badges were judged in the registry (tests, harness) and the drawing
  code is the shared badge row, untouched here.
- No host with an API below 46 was run (read in the loader).
- Why the first two live fights ended after one hit each was not chased; the log shows the room re-entered
  and the next fight started.
- A hit landing before m202 rolls was not tried.

## Owner check

In Settings › Mods turn on "Allow cheat mods", then Magic Urn helper (1.1.0). Fight the urns in the Cavern of
the Stolen Fayth: a gold RIGHT badge sits over the urn to hit next, and a light-blue TARGET badge over the
urn under your cursor. Hit the badged urn: RIGHT moves to the next un-hit urn (the real urn first, then the
lowest copy), and when every un-hit urn except the trap is spent it goes. Leave the fight: nothing stays.
In any other fight (Evrae's airship fight too) and on the field there is no badge of this mod. Switch the mod
on during the fight: both badges appear at once. In the log, the `magic-urn-helper:` lines of a new fight
start at `hit_mask 0`, not 16.
