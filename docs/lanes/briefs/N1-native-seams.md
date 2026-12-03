# Lane N1 `native-seams`: pause and step, fast skip, map jump, rumble, stop, import follow-ups

Read, in order: `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree),
`docs/superpowers/specs/2026-12-03-ffx-unity-design.md` (sections 4.1, 5, 6, 9, 10.1),
`native/include/ffx_unity_core.h` and `native/ffx-unity-core/src/` (game.rs, abi/), and ffx-rust's
`docs/host.md` ("The clock", "Game speed") and `crates/ffx-host/src/clock.rs`. Write in English.

## Goal

The native seams the Unity side needs and the reviews found missing, each with a C ABI call, a test,
the typed C# wrapper in `FFXU.Interop.FfxGame` and a line in `unity/FFXUnity/Assets/FFXU/Interop/README.md`.

## Scope

1. **Exact pause and single step** at the frame boundary. Today the clock clamps speed to 0.25-8 and
   has no pause (`ffx-host` `Clock::SPEEDS`). Add `ffxu_set_paused(g, on)` (the game holds at the next
   frame boundary: no update runs, game time stands still, audio keeps its queue and goes silent or
   holds) and `ffxu_step(g, n)` (while paused, run exactly n updates and hold again). Implement it in
   `native/` around ffx-host's frame boundary (the clock's `at_boundary`, the lockstep machinery the
   replays use); `upstream/` stays read-only. If it needs an upstream change, design the smallest one
   and write it up in your report instead.
2. **Run without presenting, uncapped** (design section 9's near-instant skip): `ffxu_set_fast(g, on)`:
   the core runs updates as fast as the host allows (no frame-limiter sleep, the virtual-clock path
   or `set_frame_interval(Some(0))`), snapshots still published, audio muted. Measure updates per
   second at Besaid with it on (the number goes in your report).
3. **Map jump**: `ffxu_request_map_jump` returns an error today because ffx-host's `Request` has only
   DevSave and Battle. Look at how `harness.rs` jumps maps and whether a frame-boundary request can do
   the same safely. Implement it if it can be made safe; otherwise document exactly why not.
4. **Rumble**: upstream gd-ffx forwarded `bridge.vibration` to the pads; the port dropped it. Add
   `ffxu_pad_vibration(g, index, out)` and the GameInput side (Unity's `Gamepad.SetMotorSpeeds`).
   GameInput.cs is B1's: add the few lines needed and say so in the commit.
5. **Bounded stop**: `ffxu_stop` waits without limit for the game's threads; gd-ffx gives up after
   2 s. Bound it; a stop that times out returns its own code and still frees what can be freed.
6. **Pad packet contract**: document in the header that the game decodes a pad only when its packet
   number changes.
7. **Import follow-ups**: `ffxu import --all` leaves out `chr-motions` (gd-ffx uses them only in its
   editor; a flag brings them back); `ffxu doctor` checks free space for the cache (at least the
   measured full import, 9.7 GiB, with the on-demand estimate) and reports it; texture requests use a
   bounded worker pool, not a detached thread each.

## Gate

- `tools/native.sh` clippy clean, tests green with and without the game (new tests for each seam:
  pause holds the update number still for 1 s; step(5) advances exactly 5; fast mode's updates per
  second; stop returns within its bound with a stuck thread simulated if possible).
- A Unity player check: the F12 overlay's pause and step (B5's controls, labelled unavailable today)
  work through the new calls: change the label and wire them (`Runtime/Debug/` is B5's; B5 has
  finished, so make the small change yourself and say so).
- Linux and Windows builds of the library; 86+ exports matching the header.
- Privacy clean; nothing of the game in git.

Commit in your worktree, `lane(native-seams): ...`. When a slice is green, ask the lead to land it.
Report at most 400 words.
