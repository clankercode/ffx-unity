# mp-stage1-polish: report

Branch `lane/mp-stage1-polish` from `853053734`.

| Commit | What |
|---|---|
| `9e00b019e` | 1: `c_header_calls_the_library` runs in its own process |
| `ddfef809d` | 2: a borrow's waits count once an update |
| `1a4791c4f` | 3: dials wait 0, 250, 500, 1000, 2000 ms until a link has held 5 s |
| `279ef03fd` | 3: Settings > Mods > "Multiplayer relay" (empty: public relay), `ffxu.net.relay()` |
| `ea14e429e` | 4: `leader.speed` 0 while held; `room.id` and `scene.bits` documented |
| `c48fe6c76` | 5 (a)-(e) |
| `28345e582` | 3: the relay field, and the sliders' older value field, were unreadable when open |

## Red, then green

- Native red: smoke test after the archive test `left: 33, right: 0`; borrow given back at look 600 of one update.
- `tools/native.sh` clippy, build linux, install-unity linux: exit 0. The brief's `--lib` filter: 48 passed. Full
  `test linux`: 1289 passed, 0 failed, 4 ignored. Smoke test beside the archive tests, 8 threads: 40 of 40 runs passed.
- EditMode red: 31 new tests failed, each for its reason; then the field test (contrast 1.04, wants 7).
- EditMode green at `28345e582`, the brief's filter plus this lane's classes: 837 run, 836 passed, 0 failed, 1 skipped
  (needs a graphics device); 11 of them against the real relay on loopback.
- `tools/unity.sh check`: exit 0. `check-test-filter.py`: ok (the brief's filter needed `Api62`). Privacy: clean.

## In a player (x-boss, hidden)

- At `28345e582`: `--selftest-slider-control` passed twice; it types in the relay row with virtual keys.
  One run's pictures were all black, cause not found; the other's show both fields readable.
- At `c48fe6c76`: `--selftest-world-marks`, `--selftest-ux` and both room maps passed.

## For the reviewer

- **A public relay is built in now**, as the brief asks. Network mods stay off by default; automated runs and EditMode
  tests refuse any relay that is not loopback.
- `NetAddress.cs` moved to the Runtime assembly, same namespace and GUID.
- Five `ModsPageUiTests` step once more, for the new row; no assertion dropped.

## Not verified

- The label's fade-in after a load: EditMode only.
- `room.id`'s 12 updates: from ff33's research and the code, not measured.
- `DynamicTransform`'s cost: not measured.
- A pad or a real keyboard on the relay row: not tried.

Left: `.scratch/mp-stage1-polish/` (logs `red-*`, `green-*`, `n-*`, `p*`; `pics/`) and `.scratch/unity-mirror` (5.7 GB).
