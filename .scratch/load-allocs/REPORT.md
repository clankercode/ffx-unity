ready 516f06f5

Native only, nothing for Lua: no new behaviour to expose.

**Changes**
- `cloth_bind.rs:63,66,85,211`: the memset thunk fills from a static 16 KB zero block when the fill byte
  is 0, else through a 4 KiB stack block in chunks. Same bytes, same refusals.
- `load_stalls.rs:91,194,198,1051,1068`: `ZlibScratch` keeps one `zlib_rs::Inflate` per thread;
  `uncompress_kept` is zlib-rs's private `uncompress2` over it, reset per block. The flate2 fallback stays.
- `message_text.rs:934`, `message_text/tests.rs:5,7,14` (visibility only, outside the brief's files):
  the crate's one counting allocator becomes `allocations_in` for other modules' tests.

**Allocations per call** (the counting `#[global_allocator]`)
- memset: 1 heap buffer (up to 16 KB) -> 0. One `InsideTriangle` call: 3 -> 0; every memset of the port
  took the zero block (test counter).
- inflate: 1 state per block -> 0 (`load_stalls.rs:2204`: 24 good and corrupt blocks over one kept
  state). Once per thread: `ZlibScratch::new` makes 4 blocks, the state about 40 KB.

**Same bytes as before**
- memset (`cloth_bind.rs:356`): 36 size x fill shapes against the old filled-`Vec` path, the 32 dirty
  bytes after it untouched.
- inflate (`load_stalls.rs:2080`): 14,573 (stream, cap) cases over 2,530 streams (plain, compressed,
  empty, cut, bit-flipped, junk): result, bytes written and tail equal to `decompress_slice`.

**Player (x-left)**
- `--fast-load-verify`, devsave 90, kino07, bvyt09: `verify=22297/0` (clothFast 4411).
- Cold load (longest update holding `TkInitScene`), 3 runs, median, ms:
  - release 121 (75a9e0bc) -> this branch: bvyt09 800.5 -> 824.2; kino07 683.4 -> 650.6 (runs
    overlap).
  - Same player, only the plug-in swapped, interleaved: bvyt09 781.6 -> 781.7; kino07 674.6 -> 636.0
    (before 616-685, after 622-637). Nothing is slower.
  - Per call, a model of both paths (`bench/`): three clears 308 -> 123 ns; a 64 KB block 180.7 ->
    176.3 us.
- Sweep 7 15 27: 3/3 exact (9.334 / 6.891 / 6.681).

**Checks**
- Native: clippy clean, build ok, install ok, `test` 522 passed / 0 failed / 4 ignored over 18 binaries.
  Two earlier runs stopped: a shared-target clash, then the battle A/B's own control differing under
  load (on against off: identical).
- `unity.sh check` ok (73416d9f, 516f06f5). EditMode `FastLoad|LoadHold|Cloth`: 71 / 0 / 2 skipped of
  73 (first run 70/1: a 25 ms Burst timing test read 46 ms under load). `build linux64` ok.

**Owner check:** nothing to try.

**Left in `.scratch/`:** `load-allocs/` (report, scripts, 12 load-run logs, verify, sweep, native and
Unity logs, `bench/`, statuses) and `xleft/` (player logs `loads.py` reads).
