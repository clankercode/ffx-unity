ready e8081224c

# B234 movie-read-wait

## Outcomes

1. **Unwatched wait bounded (`UNWATCHED_MOVIE_WAIT = 30 s`).** `Classic::reading_movie_within` (`native/ffx-unity-core/src/classic.rs:718-762`) now waits on `movie_ended` using `Condvar::wait_timeout` against a fixed `Instant` deadline rather than an unbounded `Condvar::wait`. Unrelated `notify_all()` wakeups (other movies finishing) do not reset the deadline. When the bound expires while the file is still held, it returns `Err("timed out waiting for another read: <movie>")`, which `ffxu_import_movie` surfaces as `-1` with the message in `buf`, throwing `InvalidOperationException` in `FfxGame.ReadText` (`Interop/FfxGame.cs:467`) — already handled by every C# `ImportMovie` caller (`TextureVideo.cs:116-124`, `MovieFrameGenSelfTest.cs:142-146`, `UpscalerSelfTest.cs:585-589`, `F11MovieFillSelfTest.cs:355-356`, `MediaSelfTest.cs:733`).
   - **Native quit signal:** none exists. B229's quit handling (`WantsToQuit`, `_quitting`, `QuitOverMovie`, `SelfTestExit`) lives entirely in C# (`MovieView.cs`, `SelfTestExit.cs`), with no native quit flag or ABI export; `Classic` is a process-wide singleton independent of `*mut Game`, and `ffxu_stop` is per-`Game` teardown. Per brief, none was invented.
2. **Bound choice (30 s, `UNWATCHED_MOVIE_WAIT`, `classic.rs:273`).** From B226's inventory (`movies-list.txt`) and measurements via `ffx-import cat` (read-only): `lci_us.webm` (32.37 MiB, 518 blocks) reads+decompresses in 93 ms (B226 live: 0.01 s cached, 0.10-0.12 s to picture; slowest simulated read `--movie-slow-import=6`: 6 s); `opn_jp.webm` (149.70 MiB, 2,396 blocks) in 269 ms; largest stock movie `end_jp.webm` (618.26 MiB, 9,893 blocks, 7,784 compressed) in 1,313 ms (~0.13 ms/block). On a slow spinning disk (~25-30 MiB/s combined VBF read + cache write), 618 MiB takes ~20 s; C# self-test callers time out at 60 s. 30 s leaves >22x NVMe margin and slow-HDD headroom while failing cleanly at half the C# timeout.
3. **(j) Stuck block: closed with evidence (no code change).** Traced `Importer::read_movie` (`native/ffx-import/src/lib.rs:867-906`) -> `ffx_vbf::Archive::read` (`upstream/ffx-rust/crates/ffx-vbf/src/lib.rs:210-236`):
   - **Locks:** none. `Classic::movies` and `Classic::open` are dropped before `import_movie_watched`; `Importer` takes no lock; `Archive` uses positioned I/O (`pread64` / `ReadFile` with offset, no file-offset lock).
   - **Decompressor:** `flate2::read::ZlibDecoder` (`miniz_oxide`) runs purely in memory on `&stored[..]` (<= 65,535 B), finite CPU work with no I/O or lock (~0.13 ms/block combined across `end_jp.webm`).
   - **File I/O:** one `read_exact_at` of <= 64 KiB (16 pages). Only kernel uninterruptible sleep (`D` state on dead storage/NFS/FUSE) can stall inside one block; while blocked, `read.done` already stops growing so `MovieView.NoPictureWatch` (`MovieView.cs:1081-1108`) already detects "no progress for 4 s (`ImportLimit`)" and cancels/gives up. Sub-64 KiB chunking cannot prevent or interrupt a kernel `D`-state page read, so (j) is closed.
4. **ABI:** unchanged (0 signature/struct changes; 14 exports in `ffx_unity_media.h`, 245 `ffxu_*` exports in `libffx_unity_core.so`). Lua: nothing exposed (native wait bound only).

## Changes (`e8081224c`)

- `native/ffx-unity-core/src/classic.rs`: `:14` (`Duration`, `Instant`), `:264-273` (`UNWATCHED_MOVIE_WAIT`), `:598-608` (doc), `:699-762` (`reading_movie` / `reading_movie_within`), `:1644-1859` (3 new tests).
- `native/ffx-unity-core/src/abi/media.rs:153-157`: doc comment on `ffxu_import_movie`.
- `native/include/ffx_unity_media.h:33-37`: comment on `ffxu_import_movie`.
- `unity/FFXUnity/Assets/FFXU/Interop/FfxGame.Content.cs:175-178`: XML doc comment on `ImportMovie`.
- `unity/FFXUnity/Assets/FFXU/Interop/README.md:79-81`: doc note on `ImportMovie` 30 s bound.

## Tests & Checks

- **New native tests** (real threads + `Barrier`, zero sleeps-as-sync, `classic.rs:1644-1859`):
  - `unwatched_wait_gives_up_at_the_bound`: fails at 80 ms bound with `"timed out waiting for another read: lci_us"` even while another thread repeatedly finishes `"luca_480"` (`notify_all`), leaving holder/registry intact.
  - `unwatched_wait_goes_on_as_soon_as_the_holder_ends`: wakes immediately (< 2 s against 30 s bound) when holder finishes; `most == 1`.
  - `poisoning_still_frees_the_file_and_wakes_unwatched_waiter`: poisons `classic.movies` on a thread, holder panics in body, `MovieReading::drop` frees the file and wakes waiter through `wait_timeout`.
- `tools/native.sh clippy`: 0 warnings (`ffx-import`, `ffx-unity-core`, `ffx-state-cs`).
- `tools/native.sh build` & `install-unity`: OK; verified `"timed out waiting for another read: "` in installed `libffx_unity_core.so` (245 `ffxu_*` exports).
- `tools/native.sh test` (with game): 615 passed (`ffx-import` 71, `ffx-state-cs` 2, `ffx-unity-core` 529 unit + 13 integration; all 10 `movie_read_tests` ok), 0 failed, 4 ignored, 0 game-gated skipped.
- `FFX_GAME_DIR="" tools/native.sh test`: 615 passed, 0 failed, 4 ignored, 48 game-gated skipped.
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Movie|NoPicture|Quit"`: 189/189 passed, 0 failed, 0 skipped (3.92 s).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- `.scratch/movie-read-wait/`: `PROMPT.md` and `REPORT.md` only (temporary Unity check/EditMode logs deleted).
