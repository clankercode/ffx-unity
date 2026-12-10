review load-allocs: land
843994df (no code commits by the reviewer; code head is the lane's 516f06f5)

Reviewed `git diff ffxu-dev...HEAD` (cloth_bind.rs, load_stalls.rs, message_text visibility). ffxu-dev had not moved. No bugs found, no fixes made.

## Findings

1. Memset (`cloth_bind.rs:63-107,213-223`): same bytes. The thunk refuses `n > MAX_FILL` or unmapped `dst..dst+n` before
   calling `fill`, so `ZEROS[..n]` (n <= 0x4000) and the chunked 4 KiB loop write only inside the mapped target. The fill
   is constant, so overlap and alignment cannot matter. The fill byte is still the low byte of arg 1. The test
   (`cloth_bind.rs:~356`) compares 12 sizes (0, 1, 7-9, block-1/block/block+1, 2 blocks+3, the port's 0x3000/0xc00,
   MAX_FILL) x 3 fills (0, 0x5a, high bits set) against a real filled-Vec `write_bytes` into a second arena region, over
   dirty memory, with 32 dirty tail bytes checked, and counts 0 allocations on the new path (and the old path's 1).
2. Inflate (`load_stalls.rs:1068-1106`): `uncompress_kept` reproduces zlib-rs 0.6.9 `uncompress2` (checked against the
   source in the cargo registry: stub byte for an empty output, the `left + avail_out` rule, NeedDict -> DataError,
   BufError with room left -> DataError, result clamp). `Inflate::reset(true)` goes through `reset_with_config` -> `reset`:
   the window is cleared, error message dropped, mode/checksum/flags/dmax/bit reader/totals reset, so no history leaks
   between streams. A failed or truncated stream leaves a state that the next `reset` fully re-initialises; the equality
   test runs thousands of failing streams through ONE state interleaved with good ones. Output capacity: same slice,
   same Z_BUF/Z_DATA mapping, flate2 fallback unchanged.
3. Threads: `ZLIB_SCRATCH` is a `thread_local` `RefCell`; the only borrow sites (`verify_zlib`, `fast_zlib_uncompress`)
   hold it across `inflate_fast` only, which calls no callback and no guest code (the `next.call` in verify happens after
   the borrow closure ends). Re-entry is therefore impossible. The ~40 KB state is dropped by the thread-local
   destructor when a thread exits (`Inflate: Drop` -> `inflate::end`). No new `unsafe` in the lane.
4. Tests are real: `kept_inflate_is_decompress_slice_byte_for_byte` (2,500+ streams: stored/fixed/dynamic via flate2 and
   zlib-rs deflate, cuts, bit flips, trailing bytes, junk, dictionary and bad-header streams; caps 0, 1, half, len-1,
   len, len+64; 10,000+ cases) compares result AND the whole output buffer with a 64-byte guard tail against
   `inflate_fresh` (the old `decompress_slice` + flate2 fallback), and asserts every outcome kind occurs.
   `kept_inflate_allocates_nothing_per_block` counts with the crate's `#[global_allocator]` (thread-scoped, disarmed on
   unwind) and first proves the counter sees the old path's 1 allocation, so a 0 is meaningful. `message_text` changes are
   visibility only.
5. Cost: lane measured cold load (longest update holding TkInitScene), 3 runs, median, same player with only the
   plug-in swapped and interleaved: bvyt09 781.6 -> 781.7 ms, kino07 674.6 -> 636.0 ms; per-call model 308 -> 123 ns
   (memset) and 180.7 -> 176.3 us per 64 KB block. That is the right measurement and the right conclusion (nothing slower;
   the win is allocator traffic, not wall time at this scale). Three runs per side is thin for sub-1 % claims, but no
   claim of a speed-up is relied on for landing; no more needed.

## Checks (reviewer, on 843994df)

- `tools/native.sh clippy`: clean. `build`: ok. `install-unity`: ok (built at 843994df).
- `tools/native.sh test`: 522 passed / 0 failed / 4 ignored over all binaries.
- `tools/unity.sh check`: ok (exit 0).
- `tools/unity.sh test EditMode "FastLoad|LoadHold|Cloth"`: 71 passed / 0 failed / 2 skipped of 73.
- `xleft.sh sweep 7 15 27`: not run, since I changed no code (the lane's own sweep: 3/3 exact).

## Follow-ups

- None required. Optional: the lane's cold-load A/B could use more than 3 runs per side if a future claim needs a
  sub-percent delta.
