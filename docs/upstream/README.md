# Upstream patches and proposals for ffx-rust

`upstream/ffx-rust` stays untouched and read-only. FFXU separates patches it **carries**
locally at build time from **proposed** changes kept here only as write-ups.

## Carried patches

`ffx-rust` is dual-licensed `MIT OR Apache-2.0` (`upstream/ffx-rust/LICENSE-MIT`,
`upstream/ffx-rust/LICENSE-APACHE`), which permits building a locally patched copy while
retaining the original copyright and licence notices.

### How carried patches are applied

- `docs/upstream/carried-patches.txt` lists the patch filenames under `docs/upstream/` to
  apply, in order.
- `tools/ffx-rust-source.sh` (invoked automatically by `tools/native.sh` for `build`,
  `test`, and `clippy`) exports the pinned `upstream/ffx-rust` commit via `git archive`
  into `<main-tree>/.build/ffx-rust-patched/<rev>-<patch-hash>/`, applies every listed
  patch strictly (`git apply --check` / `git apply`, failing loudly on any mismatch), and
  writes gitignored `native/.cargo/config.toml` with `[patch.ffx-rust]` pointing every
  `ffx-*` dependency in `native/Cargo.toml` at that single canonical path.
- Because every worktree points `[patch.ffx-rust]` at the same canonical directory under
  the main tree's `.build/`, all lanes share one Cargo target cache (`$shared/.build/cargo-target`)
  without recompiling `ffx-rust`. Changing the pinned revision or any carried patch creates
  a new `<rev>-<patch-hash>` directory automatically.
- `native/ffx-unity-core/build.rs` inspects the active `ffx-rust` source (`FFX_RUST_DIR`
  or `native/.cargo/config.toml`) to detect capabilities added by carried patches (such as
  `Heap::used`, enabling `cfg(ffx_host_heap_used)`).

### Currently carried

| Patch | Pinned rev | Why it is carried | Write-up |
| --- | --- | --- | --- |
| `ffx-host-resource-leak.patch` | `0bdfabe` | Without it, `ffx-host` never releases D3D11 resource CPU copies and never splits/joins freed heap blocks; the 512 MB host heap fills after ~19 room loads, causing missing NPCs, T-posed animations, failed audio/magic loads, and a game-thread crash. | [ffx-host-resource-leak.md](ffx-host-resource-leak.md) |
| `ffx-sound-mix-buses.patch` | `0bdfabe` | Tags every voice with its bus (music, ambience, voice, effects, movie) and lets the platform mix one buffer per bus with its own frame count, so FFXU keeps the music and ambience in real time while the rest follows a sped-up game (lane B24). The summed path is unchanged. | [ffx-sound-mix-buses.md](ffx-sound-mix-buses.md) |
| `ffx-script-debug-hooks.patch` | `0bdfabe` | Adds zero-cost-when-off observer hooks in `ffx-script`'s Rust-ported `Script_Run` and `atel_remove_ctrl_work`: memory write watches on store opcodes (`0x20`/`0x21`/`0x23`/`0x24`) and script native calls (`0x35`/`0x58`), plus opcode `0x40` breakpoint hit and ctrl-remove notifications (lane B73). | [ffx-script-debug-hooks.md](ffx-script-debug-hooks.md) |
| `ffx-host-targeted-wakes.patch` | `0bdfabe` | `ffx-host`'s sync objects shared one `Condvar` and `notify_all`ed it on every signal, so ~480 times a second every blocked game thread woke, found nothing and slept again. Each wait now has its own condition variable, listed under its handles or section, and a signal wakes only the waits it can satisfy (lane B82): 0 futile wake-ups, 2-4 points of a core less minimized, work p99 about 0.1 ms less. | [ffx-host-targeted-wakes.md](ffx-host-targeted-wakes.md) |
| `ffx-state-motion-blend.patch` | `0bdfabe` | Exposes the game's per-actor motion blend frames (`HOKAN` `+0x73a`, `NEXT_HOKAN` `+0x73c`, remaining countdown `+0x752`), live clip frame range (`+0x718`, `+0x71c`, `+0x720`, 8.8 fixed), and loop counts (`MOTION_LOOPS_LEFT` `+0x724`, `MOTION_LOOP` `+0x726`) in `ffx-state`'s `Actor` record (API 14), so the animation layer's clip sampler and cross-fader have the game's exact blend duration and active clip bounds (lane B157). | [ffx-state-motion-blend.md](ffx-state-motion-blend.md) |
| `ffx-rust-float-calls.patch` | `0bdfabe` | `ffx-hook`'s float-call helpers (`map.rs` `call_float`, `system.rs` `fcall`, `chara.rs` `st0_cdecl`) returned NaN for wider calls, so `op_circle_cross`'s 4-word `rcAngle2D` gave NaN and `_CIcos(NaN)` stopped the game at its import stub in Anima's overdrive. The helpers now route up to 12 words, and every `_CI*`/`_libm_sse2_*_precise` intrinsic gives the IEEE result without the DLL instead of stopping (lane B265). | [ffx-rust-float-calls.md](ffx-rust-float-calls.md) |
| `ffx-host-clock-speed-16.patch` | `0bdfabe` | The real clock's speed range (`clock::SPEEDS`) stops at ×8, so FFXU's Settings page and speed keys could not offer ×12 and ×16 (the owner, 2026-12-14). The range is 0.25 to 16, and the two lines of `docs/host.md` that state it follow. Nothing else changes: `Clock::set_speed` is the one clamp, and the frame limiter already sleeps `ms / speed` (lane B318). | [ffx-host-clock-speed-16.md](ffx-host-clock-speed-16.md) |
| `ffx-rust-battle-hook-routes.patch` | `0bdfabe` | `Table::chain` never fired on `MsRegistInputCue`, `MsCheckAutoInput`, `MsEffectLimitStart`, `MsEffectLimitSync` and the script natives `Native_Random` / `Native_Random16`, because their callers ran the Rust port directly; the multiplayer battle sync hooks all six. The battle calls go through the host's `call`, and the script interpreter calls a native by address when a hook sits on it. Without a hook nothing changes (lane B598). | [ffx-rust-battle-hook-routes.md](ffx-rust-battle-hook-routes.md) |
| `ffx-rust-duel-hook-routes.patch` | `0bdfabe` | `Table::chain` missed the Rust callers of `MsGetChrBit`, `MsGetBattleEndStatus`, `MsSetRamChr` and `MsCalcChrDirAll`, which a duel of six party members has to answer by team. The first three ask whether a hook sits on their address and then call it; the load calls the fourth by address. Without a hook nothing changes (lane mp-duel-six-actor-spike). | [ffx-rust-duel-hook-routes.md](ffx-rust-duel-hook-routes.md) |

### Dropping a carried patch

Once `upstream/ffx-rust` is bumped to a revision that includes an equivalent fix:

1. Remove the patch's filename from `docs/upstream/carried-patches.txt` (leave the file
   empty or with comments only when no patches are carried).
2. Run `tools/native.sh clippy`, `tools/native.sh test`, and `tools/native.sh build linux`
   (the build automatically exports a fresh `<rev>-<patch-hash>` directory without the
   dropped patch and rewrites `native/.cargo/config.toml`).
3. Verify the runtime symptom stays fixed (for `ffx-host-resource-leak.patch`: the
   four-room pose loop passes 19+ loads with no heap warning and `heap_from` matches
   upstream's API).
4. Move the patch's entry out of the "Currently carried" table above (and delete or archive
   the `.patch` file if no longer needed).

---

## Proposed (not carried) patches and write-ups

### `ffx-host-hold-clock.patch`: hold the real clock

`ffx-host-hold-clock.patch` applies to the pinned ffx-rust revision. Parking the
Unity observer at a frame boundary already stops updates, but subtracting the
hold duration with `Clock::skip` only on release allows live timer readers to
observe advancing time and then a backward jump. `set_skipped` also resets a
counter used only by virtual vsync, not the real vsync thread. The patch holds
and re-anchors the real clock under its existing mutex without changing
`is_real()`, worker scheduling, or the configured speed. With that seam, Unity
can park after publishing the boundary snapshot and release exactly one update
per step permit. Unity must still independently hold or silence audio and wake
the boundary on shutdown; freezing the clock does not park the FMOD feeder or
loader. No change has been applied to the submodule.

Without the patch (what `native/` does today, `game.rs` `discount_hold`): the
clock keeps running through a park, as in the original's own Esc menu, and on
release the parked time is taken out of the game's pacing instead,
`g_FrameLimiterLast`, the app's paused time (`app +0x28`) and the play-time
stamp, so the updates after a park or a step run one frame each, nothing
catches up, and the park counts as play time. A voice-synced cut scene still
catches up with its voice, which kept playing. With the patch it would not
catch up but trail its voice instead (the held clock also stops the cut-scene
sync clock), unless FMOD is held too.

After applying in a separate ffx-rust checkout, run
`cargo test -p ffx-host --lib held_real_clock_is_constant_for_all_readers`.

### Other upstream notes

- [Atomic save writes](ffx-host-atomic-save-write.md)
- [Load save bytes](ffx-host-load-save-bytes.md)
- [Movie audio EOF](ffx-host-movie-audio-eof.md)
- [Per-draw primitive topology](ffx-host-vfx-draw-topology.md) — a glow-order field sampled
  on entry and stored on ffx-host's captured VFX frame would remove Unity's FXDR sidecar,
  and per-draw primitive topology would remove the local pre-capture scan.
- [The movie decode wait](ffx-host-movie-decode-wait.md) — a movie above 1× waits on its game-side
  VP8 decode, which FFXU never draws; the trace and a suggested option to skip it. FFXU now skips it
  locally (no host patch): see the note at the end of that page.
- [The render pass on the null back end](ffx-host-null-render-cost.md) — on `gfx::Null` the game's render pass is still
  the largest part of a frame (53-67% of a field frame). FFXU skips the world's draw locally
  (`world_skip.rs`, no host patch); a "no frame shown" host option is suggested for that and the effects' mesh draws.
- [A window's shown line](ffx-state-message-shown-line.md) — `ffx-state` reads a message window's text from the
  script's record (`+8`), which keeps the field's last line when the game puts up a battle line itself; the TO
  message record's `+0x5c` is the line shown. FFXU reads that locally (`message_text.rs`, no upstream change).
- [Cloister of Trials skip vs `ffx-wasm`](ffx-wasm-cloister-skip.md) — differences and fixes found while
  bringing all six Cloisters of Trials and their Destruction Sphere chests live in FFXU relative to
  `runtime/web/games/ffx.js` at `6488439` (Kilika/Djose/Macalania chests, dual-flag write ordering,
  Macalania's `y < 75` height guard, and Baaj Temple Anima bit verification).
- [Cloister of Trials skips](../cloisters/README.md) — the reference behind that note, one page per cloister.
- [Missing `g_PhyreScene` thunks `0x00638f50` / `0x00638f80` stop the Farplane entrance](ffx-prender-scene-thunks.md)
- [Table hooks skipped by direct Rust calls in `ffx-rust` / `ffx-script`](ffx-rust-hook-table-bypass.md) — lane B255 census of every FFXU table hook against `ffx-rust`: `ffx-script`'s `native::find` shortcut and intra-crate direct Rust calls that bypass `Table::chain` entries, with options for upstream.
