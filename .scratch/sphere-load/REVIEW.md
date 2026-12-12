land with follow-ups
reviewed head 46d5c2967

# Review B254 sphere-load (Opus, medium)

The lane's diagnosis is right, but as reported (4b8d91c03) the fix did not work in the game. It had two bugs. Both
are fixed here, each in its own commit with a test that fails before the fix.

## Findings

1. **The rule against the game: confirmed.** The game's own code sets the return point in three places:
   - `BackupEventJump` (native 0x016f, `0x0085c430`) writes record +0xb8 = v and +0xba = the current map, then calls
     `TkBackupEventJump` (`0x0088e800`).
   - `TkInitScene` (`0x0088e070`) sets +0xb8/+0xba to the entrance just used, but only on maps that autosave.
   - `TkMenuPreSave` (`0x008b50b0`) packs the live record unchanged.

   So the game's own sphere save loads at the sphere.

2. **Regression in the lane's rule (fixed f3fa9fa86).** The lane's rule kept +0xb8 whenever +0xba named the current
   map. Two cases break it:
   - **After a title load.** The first map entry skips its autosave (counter 0x01330840), and
     `TkSetEventJump(-1)` clears +0xb8. The record then names this map with entrance 0, so a quick save or F12 Save now
     loaded at entrance 0.
   - **Leaving and coming back.** After leaving and re-entering the same map without an autosave, a stale sphere
     point was kept.

   The fix keeps the record's point only when a script wrote it since the last map entry. `TkInitScene` clears that
   mark. Otherwise the save uses the entrance the party came in by. New unit test:
   `return_point_ignores_a_point_no_script_wrote`. Under the lane's rule it fails: left (0,162), right (3,162).

3. **The hook never fired in the game (fixed f9e49ffa1).** The script VM runs 0x016f and 0x0170 as Rust
   (ffx-script `native_016f`/`native_0170`, via `call_int` → `native::find`). That path never goes through the table
   at `0x0085c430`.
   - Live on x-boss with f3fa9fa86, devsave 53's sphere save loaded at **entrance 2, not 3**: FAIL.
   - The lane's Besaid test passed only because it called `0x0085c430` itself.
   - Both natives call `TkBackupEventJump` through the table, so the hook now sits there. It records the point only
     when the argument is the live record; FFXU's own pack calls it on a scratch copy.
   - The Besaid live test now does what `native_016f` does: writes +0xb8/+0xba, then calls 0x0088e800. It fails on
     the old hook (left 2, right 0) and passes on the new one.

4. **The 634 calls of 0x016f in 104 scripts.**
   - Nearly all are sphere calls (`0x5e` push, then the entrance).
   - A few non-sphere calls pass entrance 0: bsil0000 w0, luca0100, lchb0201/0601/1300, bvyt1200, testpub2. A save
     made after one of these, on the same map and before the next map entry, loads at entrance 0. The game's own
     record would do the same. Acceptable.
   - 0x0170: no calls.

5. **Saves and loads by path:**
   - Quick save and F12 Save now share `pack_at_boundary`, so both get the same rule.
   - Esc load and title load both go through `MapJump(-1, 0)`, which reads +0xb8/+0xba.
   - Saves in battle are refused ("Not in battle").
   - Autosaves are written by the game's own `TkInitScene`, so they are unaffected.

6. **"A quick save away from a sphere loads at the sphere, as in the game."** This is only a side effect: the
   original game has no quick save. With the review fixes, a quick save loads at the sphere only if the sphere's
   script ran on this map since the last map entry. If the party enters by another door and saves away from the
   sphere, the save loads at that door. Checked live, below.

## Fixes (each with a test that fails before it)

- f3fa9fa86: keep only a return point a script wrote since the last map entry. New unit test.
- f9e49ffa1: catch the point at `TkBackupEventJump`, not at the natives. Besaid live test changed.
- 46d5c2967: the self-test now also checks quick saves:
  - after the title load, a quick save loads at the current entrance;
  - after entering by S, a quick save made away from the sphere loads at S;
  - for each quick save, the file's +0xf8/+0xfa are checked and then it is loaded from Esc → Saves.

  dev-tools.md updated.

The self-test cannot pass when it saves at the wrong place. Each save checks the file's +0xf8/+0xfa against the
expected entrance and map. Each load then checks the arrival entrance and requires the leader within 6 units of the
expected spot. Proof: the f3fa9fa86 build failed live at the first check.

## Checks (final head 46d5c2967 unless noted)

- `tools/native.sh clippy`: exit 0.
- `tools/native.sh test`: 629 passed / 0 failed / 4 ignored, including the game-gated Besaid live test.
- Rule broken on purpose:
  - lane rule → new unit test fails (0,162) vs (3,162);
  - always-keep rule → `return_point_drops_a_point_left_by_another_map` fails (2,162) vs (3,162);
  - old hook → Besaid live test fails (2 vs 0).
- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "Save"`: 150 total, 148 passed / 0 failed / 2 skipped. Run on the self-test edit;
  since then only a log-line wording change.
- Live on x-boss (hidden), `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-load-review`, devsave 53,
  `--start-entrance=2`, player f9e49ffa1: **PASS**.
  - Sphere save: file entrance 3. Esc load → entrance 3, 0.0 from the sphere. Title load → entrance 3, 0.0.
  - Quick save Q-2 right after the title load → entrance 3.
  - Quick save Q-3 made after entering by 2, 1069 units from the sphere: loaded from the sphere's spot, it arrived
    at entrance 2, 0.0 from where it was made.
  - Pictures looked at (`review/shots/`): `sphere-load-1-esc` (Tidus beside the sphere) and `sphere-load-3-quick`
    (Tidus at the door-2 end of the plains, the sphere far off).
- `tools/xleft.sh sweep 7 15 27` on x-left, player 46d5c2967: 3/3 PASS, 3 exact map/update matches, median / worst
  6.918 / 9.262.

## Follow-ups

- A quick save still loads at the sphere when it is made after the sphere's script ran but before the next map entry
  (e.g. saving at the sphere, then walking away within the same room). Same as the game's own record. Note it if
  the owner expects "where I stand".
- Non-sphere 0x016f calls with entrance 0 (luca0100, lchb0201/0601/1300, bvyt1200, bsil0000 w0): a quick save made
  after one of them, before the next map entry, loads at entrance 0. Probably the scene's intended return point. Not
  checked live.
- Upstream: any other table hook on a script native that ffx-script runs as Rust is skipped the same way. Worth a
  note in ffx-rust's docs, or a census of `table.chain` sites on `Native_*` addresses (pickups.rs `MSG_OPEN` is one;
  its live tests pass).

## Owner check

Thunder Plains (or any area with a sphere): enter by a far door, walk to the sphere and save. Load it from Esc and
from the title; both times the party should stand at the sphere. Then enter by the far door again and quick save
there. That quick save should load at the far door, not at the sphere.
