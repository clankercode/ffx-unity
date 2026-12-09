ready b9dd5814

# B177 minigames-1x-3

## Scenes
- mtgz0700 w22 (ring throw): e6 loop polls `PadIsHeld` per frame, `BtlLabelExe` (0x7002) on a miss.
  Reason 7.
- sins0500 w7-w22 (icicles): e1 loop, distance to player <10 → battle, `WaitFrames 1`. The outer
  loop parks on `WaitForever`, so loops containing one are excluded. Reason 7.
- maca0100/0200 are the cutscenes around the escape. The escape is mcyt0000 w11-w16: guards whose
  touch e5 starts a battle, while e7 walks them (`MoveStart`). Reason 8, only while walking.
- bvyt1100 w0/w38: hold a direction 20 frames to step on, with no fail, battle or clock, like the
  cloister pedestals. No reason: not timed, and a held-pad marker would also catch the pedestals.

## Marker
minigame.rs: `CHALLENGE` :71, `PATROL` :73, `challenge_loops` :218, `patrol_ranges` :237. The live
PC check (:428-431) runs behind B170's running-worker gate. State stays a u32 (no ABI change);
reasons 1-6 unchanged.

## Census
- :961, 329 events: challenge = mtgz0700 w22 + sins0500 w7..w22; patrol = mcyt0000 w11..w16.
- :977: 0 of 361 monster scripts match any marker.

## Live (x-boss)
- Sins, devsave 108 → 324: ×2 → "x1 for a challenge loop"; leaving to 322 → ×2 after 7.5 s. PASS.
- Temple, devsave 59 (guards parked): 40 s at ×2. PASS.
- Besaid, devsave 7: 45 s at ×2. PASS.
- No devsave reaches the ring throw or a walking patrol; census and unit tests cover them.

## Checks
- clippy clean; native 404/0/2; `nm -D` shows `T ffxu_minigame_state`.
- `unity.sh check` ok; EditMode filter 40/40; player build ok.
- Sweep 7 15 27: 3/3 exact, median/worst 6.90/9.39.

## Cost
Besaid, 2×600 updates, b170 → b177:
- mean 30.5 → 34.7 µs
- p99 53-66 → 58-62 µs

Temple mean 24-26 µs, under 0.05 ms.

## Lua
Nothing exposed. It is a read-only native scan, and the drop is B163's C# (`MinigameSpeed` names
7/8). Mods have no use for it.

## Owner check
At ×2, enter Inside Sin's icicle room, the Macalania Temple escape or Gagazet's First Trial. The
toast shows ×1 ("a challenge loop" / "a patrol"), and ×2 returns after. Bevelle's moving floor stays
at ×2.
