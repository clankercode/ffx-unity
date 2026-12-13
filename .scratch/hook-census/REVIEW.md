land with follow-ups
reviewed head ee0c62384

# B255 hook-census: review and fix (Opus, high)

Lane head at hand-over: 37a9c7522 (agy Neon). Reviewed head ee0c62384: review commits plus a merge of ffxu-dev at 1efa3aa3a (B252).

## Census rows checked

- Every partly/no row, 8 in all, checked against pinned upstream/ffx-rust. All are correct.
  - **0x00858b50 Native_MsgOpen.** Bypassed by `call_int` → `native::find` (run.rs:244-249) and by native_msg.rs:341.
  - **0x008b7ca0 TOGetMessageStatus.** Bypassed by window.rs:267.
  - **0x008b6b70 TOGetControlPadStatus.** Bypassed by window.rs:1292.
  - **0x0086c8b0 Atel_WindowsBusy.** Bypassed by helpers.rs:4615.
  - **0x008641e0 Script_Run.** Bypassed by helpers.rs:1066 and 1095.
  - **0x008653f0 AtelDecodeSignal.** Bypassed by helpers.rs:1073, 4011 and 7521, and by signal.rs:613.
  - **0x0082a5e0 Ch_ReadSync.** Bypassed by handle.rs:1393 and 1401.
  - **0x0076c320 CDfileSize_CD.** Unported dead chain; ffx-host mods.rs:420 skips it.
- More than 15 risky "yes" rows checked: every shim that ffx-script's `native::find` names, and every hooked function that has a Rust name in the same crate. Each was checked with `rg` on its Rust name in upstream. No missed bypass on a hooked address.
- **One gap, for the opt-in `--shadow` recorder only.** `AtelInitBasicWork` (0x0086cb00, helpers.rs:7521) and `AtelExecReturn`/`AtelExecReturn2` (signal.rs:613; 0x00869350 from ffx-battle via helpers.rs:2787) call `atel_decode_signal` directly. atel_shadow does not record those decodes. The C# VM sees their bytes as engine changes, so nothing breaks; it only loses coverage. The row and the upstream note are updated; listed under follow-ups.
- Three rows annotated with "review:" notes in census-table.md: 0x008653f0, 0x008b8530 and 0x006f0860.

## Fixes (review commits)

- **4cb1da53a: pickups test goes through the script VM.** The lane's test called 0x008ade10 itself, the B254 anti-pattern, so it could not catch the bypass. The new test puts Native_MsgOpen (0x006a) in a synthetic NATIVE_TABLES group and dispatches it with `run::script_call_native`. That is the real `call_int` → `native::find` path, with every `native_msg_open` callee registered. It also covers a reused window: the window word changes 0x7000 → 0x7400 and the toast is no longer hidden.
- **0256c5db8: two small fixes.**
  - `hook_census::enabled()` reads `args_os()`. `env::args()` panics at boot on a non-UTF-8 argument, and it runs at every boot.
  - The upstream note now gives one decision. AtelExecReturn2 is added to it.
- **319b19426: opt-in trace line.** A `--msg-trace` line `STATUS3_HELD` is logged when TOIsMessageStatus3Pressed is answered 0 while the window is held. That lets a live run show the new path. It costs nothing without `--msg-trace`.
- **ee0c62384: merge of ffxu-dev** (B252 menu-models). No conflicts.

## Each lane fix

- **Pickups (0x008ade10).**
  - Reached by the script VM's Native_MsgOpen and by the table routes.
  - `window < 8` is read before `next`. msg_skip shares the chain; each link calls `next` once.
  - Pickups off: the hook returns `next`'s value unchanged.
- **msg_skip (0x008b8530).**
  - Returns 0 only when `is_main && fast_enabled && eax != 0 && held`.
  - Fast skip off: the original value comes back.
  - Live, it is reached only by the battle MsgWaitClose polls (0x7043/0x70a9, native_btl2.rs:835/869): 358 calls in battle, 0 in any field run. Fast skip never makes a battle message eligible, so the held-0 path is a safety net that never fires today (STATUS3_HELD logged 0 times). It is harmless and kept.
- **atel_shadow (0x008641c0, 0x008683e0, 0x0086e8d0).**
  - Guarded by `is_main && !INSIDE` and the InsideGuard. A top-level direct caller records once; the Script_Run and DecodeSignal chains below it go to `next` while INSIDE.
  - Active only after `ffxu_enable_atel_shadow`.
- **load_stalls (CdReadSync inside Ch_Allocate2).**
  - The `IN_READ_SYNC` guard stops double counting when Ch_ReadSync was itself table-routed.
  - No behaviour change; the chain only counts.
- **file_mods.** The dead CDfileSize_CD chain was removed. The remaining two chains are asserted.

## Mutations (each re-run; .scratch/hook-census/review/mutations.log)

- **Pickups hook back on 0x00858b50.** Fails at tests.rs:418 (left 0, right 1).
- **msg_skip without the 0x008b8530 chain.** Fails at msg_skip.rs:1500 (left 1, right 0).
- **atel_shadow without the direct-caller chains.** Fails at atel_shadow.rs:807 (got []).
- **load_stalls without the t_cd_sync count.** Fails at load_stalls.rs:2468 (left 0, right 1).
- **load_stalls without the IN_READ_SYNC guard.** Fails at load_stalls.rs:2481 (left 2, right 1: double count).

## hook_census.rs

- **Cost when off.** `Tracker::begin` with `on=false` does nothing; `track` is just the `register` call; `finish` returns early. No link is installed, so the game pays no per-call branch.
- **Thread safety.** Counters are AtomicU64 with Relaxed `fetch_add`. ENTRIES is a Mutex. ACTIVE and REPORTED are atomics, and REPORTED's swap prints the report once.
- **Chain order.** `finish` is the last table change before `boot_opts` (game.rs:1025). The counter is pushed last, so it is the outermost link (`links[left-1]` runs first). It calls `next.call` once and returns its Ret unchanged, so return values are untouched.
- **Dump.** It happens at both quit paths (game.rs:440 and 1137). `ffxu_hook_census_dump` is exported, but nothing in C# calls it.
- **Keep it in the product as an opt-in dev flag.** It costs nothing when off, and it is the only live detector for this bug class. Live, it caught nothing wrong.

## Live proofs (x-boss hidden, `--hook-census`, player at 319b19426; logs in .scratch/hook-census/review/live-*)

- **Pickup, `--selftest-pickup --devsave=6`: PASS.** Toast mode: window opened in snapshot 2077, Antidote ×2 in the toast feed, and asking again gave nothing.
  - 0x008ade10 fired 7×, MsFieldItemGet 1×, TkBtlEndGetText 2×.
  - Classic (`--pickups=classic`): PASS, 0 toast rows, game window confirmed.
- **Message skip, `--selftest-msg-skip --devsave=27 --msg-skip-warp=77,0 --msg-skip-worker=12 --msg-skip-double-ms=50`: PASS.** Line 1 was dismissed fast and line 2 was held 606 ms after the second confirm, matching B98's 606 ms.
- **Two msg-skip runs that failed because of the self-test setup, not the code.**
  - Without the warp, the run lands on map 123, where worker 12 has one line, so "Line 2 never appeared".
  - Devsave 8 w20 is a 12-tick game lock: HOLD_LOCK 5/12 held press 2. That is correct behaviour; the self-test was set up wrong.
- **Save written, `--selftest-saves-menu --devsave=7`: PASS.**
  - debugSave_Internal 0x006f0510 fired 2×, TkBackupEventJump 0x0088e800 5×.
  - 0x006f0860 stays 0. It is reached only through the game's own save-sphere menu (state 4, cdecl through the table), not a bypass.
- **Battle to victory, `--selftest-results-load-flash --devsave=7 --rlf-battles=1`.** MsBtlGetTerm 1×, TkBtlEndGetText 14×, 0x008b8530 358×.
- **FMV, `--selftest-movie --devsave=22`: PASS.** PVideoPlaybackWin32_open 1×, vpx_codec_decode 47×, CDataFrameQueue_Front 114×.
- **What stays at zero.** The 22-37 zero-count hooks left per run are all scene-specific: the dream overlay, HSV tint, Farplane thunks, the VU1 O-shape, the 3D LUT, footsteps while standing, and the save-sphere menu. The riskiest zeros the lane reported (save, chest, battle end, FMV) are now proven reached.

## Checks (head ee0c62384)

- `tools/native.sh clippy`: 0 warnings.
- `tools/native.sh build linux` and `install-unity linux`: OK.
- `tools/native.sh test`: 636 passed, 0 failed, 4 ignored. Before the merge it was 634/0/4.
- `tools/unity.sh check`: FFXU compile ok.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hook-census-review tools/xleft.sh sweep 7 15 27`:
  - player synced from ee0c62384: 3/3 PASS, 3 exact map/update matches, median 6.918, worst 9.266;
  - also on 319b19426: 3/3 exact, median 6.926, worst 9.264.
- Privacy check: clean on every commit.
- Clean-up:
  - x-left and x-boss `clean --all` done (292 MB and 583 MB);
  - the old /data/shared/ffxu-runs/hook-census was already gone;
  - /tmp/hc-review removed.

## Follow-ups (BACKLOG)

1. The atel_shadow recorder misses the decodes in AtelInitBasicWork (0x0086cb00, helpers.rs:7521) and in AtelExecReturn/AtelExecReturn2 (signal.rs:613, 0x00869350). Chain 0x0086cb00 and 0x00869350, or ask upstream to route `atel_decode_signal` through `host.call`. This affects shadow coverage only.
2. The msg_skip self-test needs a warp when the save's room has no two-line talk. Record a working argument set in MsgSkipTest.cs: devsave 27, `--msg-skip-warp=77,0`, worker 12.
3. The `env::args()` boot panic on a non-UTF-8 argument also exists in msg_skip.rs:139 (`trace_enabled`) and message_text.rs:194. Switch them to `args_os()`. The same class as the fix in 0256c5db8; outside this lane's diff.
4. Upstream decision (docs/upstream/ffx-rust-hook-table-bypass.md): ask ffx-script's `call_int` to call through `host.call` when the native's address has a chain. No FFXU patch is carried in the meantime.

## Owner check

- **What.** Open a chest: the pickup toast shows once, including when the game reuses the message window. Then skip a two-line dialogue fast with Message skip = Fast: line 2 must not close on the same press burst.
- **Where.** The chest is on Besaid beach (bsil0000, the chest by the shore). The dialogue is in Luca, map 77 (lchb18): talk to worker 12, a two-line talk.
- **Which save.** Developer save 6 for the chest; developer save 27, walking to map 77, for the dialogue.
