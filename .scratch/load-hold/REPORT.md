ready 4e2e2601

# Lane B95 `load-hold` report

## Order of events (saves 71/72 → Kilika dock `/map/ptkl/ptkl01/`, map 43)
Owner saw **B8 `LoadingScreen`** ("Preparing the next area…", +0.5s) while Kilika's cutscene script, camera pan, and voices ran underneath:
- **Before (save 71, x-left `--fresh`):** `19.995s` `MapChange`; `22.212s` (`u=489 ef=0`) flip starts import; `22.257s` (`ef=7`) cutscene (`eye=(-360.7,304.3,-209.4)`); `22.530s` (`ef=17`) `fade=0`; `22.726s` B8 enters (`full=1` `22.959s`); `27.697s` imported (5.49s); `29.643s` read (1.95s,86 tex); `29.852s` (`ef=237`) shown (**7.64s** post-flip,**9.86s** post-`MapChange`); `30.100s` (`ef=244`) B8 lifts—**7.89s/244 `ef`/375,808 audio frames (7.83s)** & pan to `(-354.6,288.3,-251.7)` played unseen. Save 72 (x-boss): flip `8.910s`→shown `14.241s` (**5.33s**,`ef=165`)→lifted `14.566s` (`ef=174`).
- **After (save 71, prefetched):** `27.292s` `MapChange`→`27.309s` (+17ms) `MapPrefetch` starts `ptkl01`; import (1.87s) & read (0.43s) finish before flip (`29.775s`); held 211ms (`u=490 ef=8`); `30.184s` (`ef=15`) shown (**0.41s** post-flip,**2.89s** post-`MapChange`) before `fade=0` (`ef=17`; B8 unneeded).
- **After (save 72, cold):** `10.449s` (`u=145 ef=0`) flip→`10.450s` hold→`10.503s` (`u=146 ef=7`) parked (`paused=1 audioPaused=1`)→`10.965s` B8 enters→`12.070s` imported (1.62s)→`12.516s` read (0.45s)→`12.570s` shown (**2.12s**)→`12.587s` release (2137ms;`u=146 ef=7`,audio +3,312f=0.07s,0 underruns added)→`12.816s` (`ef=14`) B8 lifts onto opening frame before `fade=0` (`ef=17`).

## Hold, speedups & Lua
- `RoomLoadHold.cs`+`StateView3D.cs`: `AudioPause.Hold("room-load")` immediately, one setup tick (0.5s fallback), then `GameHost.HoldPause("room-load")` until first shown frame; **15s** cap warns and shows partial room. Rooms ready in ≤1 frame never hold.
- `MapPrefetch.cs` prefetches on `MapChange`+cached exits (off in bench/shot); `PngDecoder.cs`+`ClassicLibrary.cs` parallel-decode glTF PNGs (`SetPixelData(...,0)`); `native/ffx-import/src/lib.rs` parallelizes `.glb` PNG encode (≤4 threads,≤3 global helpers,byte-identical). Kept in C#/Rust (not Lua): asset pipeline, pause seams, and parallel codecs need runtime/thread access.

## Load times (`--fresh`) & cost (`--bench=besaid`, x-left `--exclusive`, 1861×1024)
- Flip→shown: `ptkl01` save 71 **7.64→0.41s** (18.7×), save 72 **5.33→2.12s**; `bsil00`(7) **4.47→1.86s** (`ef 143→9`); `klyt00`(15) cold **5.39→2.25s**, warm **1.22→0.43s**; `lchb00`(27) cold **8.28→4.78s**, warm **1.17→0.44s**.
- Before: `work 3.12/4.79/5.32`, `render 0.84/1.15/1.26`, `gpu 2.43/3.88/3.95ms` (`291.2fps,p99 5.68ms`; `GPU during the run: others 0.5%/1.0%, 10 samples; GPU 54%; 800-2020/500-875MHz; CPU 25%/37%`).
- After: `work 3.10/4.75/5.29`, `render 0.82/1.13/1.27`, `gpu 2.40/3.86/3.93ms` (`294.0fps,p99 5.56ms`; `GPU during the run: others 0.5%/1.0%, 9 samples; GPU 53%; 800-2020/500-875MHz; CPU 25%/33%`). Zero cost.

## Checks, clips & cleanup
- `unity.sh check`: ok (`3b34598f`); `unity.sh test EditMode "LoadHoldTests|LoadingScreenTests|PauseHoldsTests|ClassicWorldTests|BesaidHoldTests"`: **58/58 passed** (full suite skipped per targeted-test rule); `native.sh clippy`+`test`: **0 warn, 292 passed** (3 ignored); review: approved; `xleft.sh sweep 7 15 27`: **3/3 PASS** (exact,RGB **6.897/9.349**); `check-privacy.py`: clean.
- `.scratch/load-hold/`: `PROMPT.md`, `REPORT.md`, 60fps clips (`kilika-before.mp4`,`kilika-after.mp4`,`kilika-72-after.mp4`), 5 stills, cited logs/CSVs/`sweep-report.md`. Owner saves, remote folders (`clean --all`), `.build/player` deleted. Known issues: none.
