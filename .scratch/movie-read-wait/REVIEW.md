review movie-read-wait: land
reviewed head b8516eddd

## Findings and fixes
None (0 fixes needed). Scope clean (`e8081224c` touches only `classic.rs`, `abi/media.rs`, `ffx_unity_media.h`, `FfxGame.Content.cs`, `Interop/README.md`; `upstream/` untouched).

## Checks (on `b8516eddd`)
- `tools/native.sh clippy`: 0 warnings.
- `tools/native.sh build` & `install-unity`: OK; 245 `ffxu_*` exports (14 in `ffx_unity_media.h`), `"timed out waiting for another read: "` in installed `.so`.
- `tools/native.sh test` (with game): 615 passed (71 `ffx-import`, 2 `ffx-state-cs`, 529 `ffx-unity-core` lib, 13 integration; 10/10 `movie_read_tests`), 0 failed, 4 ignored, 0 game-gated skipped.
- `FFX_GAME_DIR="" tools/native.sh test`: 615 passed, 0 failed, 4 ignored, 48 game-gated skipped.
- Flake loop (`tools/native.sh test -p ffx-unity-core --lib movie_read_tests` × 20): 20/20 `ok. 10 passed; 0 failed` (0.50–0.52 s/run).
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Movie|NoPicture|Quit"`: 189/189 passed, 0 failed, 0 skipped (3.90 s).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Judged from code only
- `Classic::reading_movie_within` (`classic.rs:718-762`): fixed `Instant` deadline resists spurious/`notify_all` wakeups; `busy` is re-checked first under the lock so a free file at the deadline proceeds; `wait_timeout` recovers `PoisonError::into_inner`; watched reads refuse immediately; registration/`MovieReading::drop` unchanged; no native quit signal exists.
- 30 s bound (`classic.rs:273`): covers NVMe/cold HDD (~20 s for 618 MiB `end_jp.webm`) and `x-left` (local game copy). `MovieView.cs:1491` uses `ImportMovieWatched`; `TextureVideo.cs:114-124` logs warning and sets `_failed = true` (no retry/hang); all 4 self-test callers fail cleanly before their 60 s limits.
- `(j)` closed: `read_movie` → `ffx_vbf::Archive::read` holds no lock, does positioned `<= 64 KiB` `read_exact_at` + in-memory `ZlibDecoder`; only kernel `D`-state I/O stalls inside a block, which `NoPictureWatch.Tick` (`MovieView.cs:1081-1108`) already catches at 4 s without `read.done` growth.
- Tests (`classic.rs:1644-1859`): barrier in `on_wait` under `classic.movies` is race-free; `elapsed >= bound` holds by monotonicity; 2 s upper bound has 25× margin over 80 ms. ABI unchanged; C# edit is doc comment only.

## Follow-ups
None.
