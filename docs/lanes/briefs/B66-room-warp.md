# Lane B66 `room-warp`: warp to any room from the room graph

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An agy lane.

## Why

REQUIREMENTS.md (dev tooling): "A fully 3d and navigable room graph, showing ... all locations ..., allows zooming in
to a local section of the room graph, warping to any of the rooms, seeing what is locked and unlocked". Lane B64
`room-graph` (landed a0d029e, owner check 61) built the graph; its review left "a Warp button on the details card".
Today no warp exists: `ffxu_request_map_jump` (`native/ffx-unity-core/src/abi/core.rs` near line 232) always refuses,
because "nothing checks that a jump is safe from the current field, battle or event state". This lane makes the jump
real, with those checks, and puts a Warp button on the room graph.

## What is known (read it first)

- **The game's own jump.** `AtelSetEventJump2(map, entrance, own)` (`0x0086ff40`) and `AtelSetEventJump`
  (`0x0086fec0`) are ported in the pinned ffx-rust: `crates/ffx-script/src/vm/bridge/helpers.rs` (`event_jump`,
  `atel_set_event_jump`, `atel_set_event_jump2`, around line 1134-1200 of the patched copy under
  `.build/ffx-rust-patched/`), and `crates/ffx-hook/src/ported/script.rs` calls it. `event_jump` acts only when the
  script context's byte 0 has bit `0x80` (field control) or `FFXIsDebug` says yes; it runs `AtelUcOff`,
  `TkSetEventJump(map, entrance)` (`0x0088ea60`), clears battle state and fades out. Story flags are not changed: the
  target room's own event runs as if walked into.
- **A tested set of refusals** from ff33's devtools `goto_room` (the same call, used by a playthrough bot): its
  research note `/data/projects/ff33/research/ffx/2026-11-22-devtools-shortcuts.md` section 5 and live findings in
  section 6, and `/data/projects/ff33/docs/control/control-mod.md` ("`goto_room {room, entrance?}`"). Refuse:
  - rooms whose event slot would crash (empty name, NULL read): 3-15, 24-40, 66, 101, 111, 114, 246, 251, 278, 281,
    328, 343-346, 378, 379, 400, 401;
  - rooms that hang (event file not shipped): 186, 216, 228, 229, 231, 232, 233, 262, 300, 304, 342, 350, 353, 357,
    358, 360, 369, 373;
  - 399 (soft reset); anything outside 0..401;
  - in battle; without field control; with the field (Triangle) menu open (field control stays true under it; ff33
    checks `g_TkMenuMainActiveMask`); with a dialog open; while an event effect plays (a jump then can crash in a
    particle draw job); during a room change or a fade.
  An entrance past the room's table falls back to 0 in the game, so any 0..255 is safe; default 0.
  Re-check each list against this port (FFXU reads the same game files; a list entry that loads fine here can stay
  refused, a crash not on the list must be added).
- **How FFXU asks the game for things:** frame-boundary requests (`Request::DevSave`, `Request::Battle`, the save
  load `ffxu_request_load_pack`) in the host; read how they are queued and run, and add the jump the same way, on the
  game thread at the boundary. If the request type lives in upstream ffx-host, carry the smallest patch the way
  `ffx-sound-mix-buses` is carried (`tools/ffx-rust-source.sh`, `docs/upstream/`), or keep it inside
  `ffx-unity-core` if that is possible; say which in the report. `upstream/` itself stays read-only.
- **The room graph:** `Runtime/Debug/RoomGraph/` (`RoomGraphView.cs` details card, `RoomGraphData.cs`), README there.
  The test helper's cloister warp (`Runtime/Debug/TestHelper/CloisterWarp.cs`) shows how a job reports progress and
  failure (`TestHelper.Say`, 5 s stall rule); its header explains why it did not use the jump: say in its comment and
  in `docs/dev-tools.md` what changed.

## What to build

1. **Native: a real `ffxu_request_map_jump(g, map, entrance)`.** Checks first, in the core, with a clear refusal text
   for each (the C# side shows it): the room lists above, battle, no field control, field menu, dialog, effect, room
   change. Then the game's own `AtelSetEventJump2(map, entrance, 0)` at the frame boundary. Return 1 when queued.
   Native tests for every refusal and for a jump that is queued.
2. **The Warp button.** On the room graph's pinned details card: "Warp here" (and an entrance picker only if the room
   has more than one entrance the exits data knows; else entrance 0). Greyed with the refusal reason when the native
   check would refuse now (a cheap query export, or try and show the error). On press: close the graph, release its
   input hold, send the jump, then follow it: the room changes to the target within 10 s, the leader has control, or
   a red line names what stalled (the 5 s rule). A line under the card warns that story flags are not changed.
3. **Locked and unlocked (the requirement's last part), as far as the game records it.** Find whether the save keeps
   which rooms or places were visited (ffx-rust `docs/formats/save.md`; the airship's destination list and the world
   map's places are candidates). If it does, dim rooms never visited and say "not visited yet" on the card; a warp
   there still works, with that warning. If the game keeps nothing usable, say so in the report and skip it.
4. **The operations menu.** Its header (`Runtime/Operations/BuiltInRows.cs` near line 11) says "No map-jump row";
   leave the menu as it is, but fix that comment and the one in `CloisterWarp.cs` so they match.

## Checks

- Native tests (each refusal, a queued jump), `tools/native.sh build linux && tools/native.sh install-unity linux &&
  tools/native.sh test && tools/native.sh clippy`.
- EditMode tests for the button's state and the follow-up's stall rule.
- A self-test `--selftest-room-warp --devsave=7 --assume-focus`: opens the launcher and the room graph, warps from
  Besaid's beach to Besaid village (`bsvr00`) and then to a room in another region that a developer save shows is
  safe (Kilika port, for one), checks the room, control and a picture each time; then tries a refused room (3) and
  checks the refusal text. Hidden x-boss runs (`tools/xleft.sh --host x-boss run --headless`), and one on x-left.
- Warp to 10 rooms across regions from save 7 and from save 18; list them in the report with what happened (room
  reached, control, anything odd: missing party members, music, a stuck event). A room that loads into a stuck state
  goes on the refusal list with the reason.
- `tools/unity.sh check`, `tools/unity.sh test` (0 failed), `python3 -I tools/check-privacy.py`.
- The sweep (`tools/xleft.sh sweep 7 15 27`) stays exact: nothing changes unless the button is pressed.

## Files you own

- Native: the map-jump export and its checks in `native/ffx-unity-core/` (and a carried patch if needed), its tests,
  `native/include/ffx_unity_core.h`, the `Interop/` call.
- `Runtime/Debug/RoomGraph/` (the button, the follow-up, the visited marks), its tests and README.
- Comments only: `Runtime/Debug/TestHelper/CloisterWarp.cs`, `Runtime/Operations/BuiltInRows.cs`; `docs/dev-tools.md`
  (the room graph and warp sections).

Other lanes now: background-power (B61, review), battle-cameras (B52; `BattleHudView.cs`, a battle camera seam),
lua-mods (B62; `Runtime/Modding/`), falling-water (R10; `Runtime/Look/FallingWater/`). If you need a hook in their
files, say so instead of editing them.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES). Developer saves only; never an owner save.

## When done

Write `.scratch/room-warp/REPORT.md` in the worktree: how the jump runs and what it refuses (with the lists' source
and any change you made to them), the 20 warps and what happened, the visited-room finding, the pictures' paths, the
checks with their numbers, and what is still risky. Commit on `lane/room-warp`.
