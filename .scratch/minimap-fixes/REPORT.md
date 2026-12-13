ready aa6569ad3

# B297 minimap-fixes

## 1. bika02 primers
- **Cause:** no map rule for primers.
- **Change:** `f011` in stand motion `0x500B1000` is marked like a closed chest (pink book, pinned).
- **Taken state:** the game's own. Each primer's `e0` tests its bit of `Native_010e` and calls `ChrHide 1` when the bit is set. `Present` leaves hidden actors out.
- **Census:** `primers.rs`, run over 329 scripts; output in `primer-census.txt`.
  - 30 workers, 27 rooms, bits 0-25 except 7. The test asserts this exact set.
  - Primer VIII (bit 7) is given by Rin in dialogue (`mihn0300`), never placed.
  - The 2 Thunder Plains agency `f011` props are never marked.
- **Live:** bika02 (devsave 64), both looks. 2 primers marked, 1 after one is taken, still 1 after a reload. Pictures: `pics/primer-*`.

## 2. azit03 minimap gone
- **Cause:** after the compilation sphere, save state `0x14` stays set. `FieldAllows` hid the map on any nonzero state.
- **Change:** the map hides only while `SaveLoadView.MachineShowsScreen`. BugReports, ShopView and the ClickToMove self-test use the same rule.
- **Class:** the state is computed per frame from the current room, with nothing cached. This covers every transition: room, battle, menu, F7 and load.
- **Live:** devsave 66, both looks, PASS. Walk azit03 → azit07 (Chimera fight won with F2+F4) → azit03. The map is back, with the primer marked. Pictures: `pics/azit-walk`.

## Tests
- `check` ok.
- `Map|Minimap|ClickToMove`: 215 total, 212 passed, 0 failed, 3 skipped.
- With both rules reverted, 3/18 fail (`proof-editmode.xml`).
- Native census: PASS.

## Cost
azit03, x-left exclusive, base → head:

| Phase | Main mean/p95 (ms) | GPU mean/p95 (ms) |
|---|---|---|
| Standing | 2.56/5.05 → 2.27/4.61 | 3.03/3.98 → 2.96/3.62 |
| Walking | 2.80/5.38 → 2.38/4.74 | 3.13/4.58 → 3.00/3.68 |

Map work is 0.17-0.31 ms → 0.17-0.27 ms. GC is 64 B/frame in both. No regression.

## Sweep
`7 15 27` on 1220ef133: 3/3 exact, median/worst RGB 6.89/9.33. The only runtime change since is the size of the marker-counts array.

## Owner checks
1. bika02 primer: pink book on the minimap and room map. Take it; it stays gone after re-entry.
2. Home: use the small room's sphere and walk out. The minimap stays up, also after a battle, Esc, F7 and a load.

## Left in .scratch
REVIEW, STATE, bench/sweep/census results, last logs, proof XML, `pics/` (evidence).
