# Click to move (`Runtime/Field/ClickToMove/`)

Lane B70 (`click-to-move`): field pointer navigation and click-to-talk over the game's live walk mesh and Atel script state.

## How a click becomes a walk

1. **Pointer gate (`ClickToMoveController`).** A field click or single-finger short tap acts only when:
   - **Settings › Controls › Click to move** is on (default on; `--click-to-move=on|off` overrides for one run);
   - the window is focused, no view captures input, the player has field control (`World.PlayerControl`), no battle, movie, room load, game menu, message window, or FFXU overlay (Esc menu, saves, name entry, cloister panel, room map, operations menu, debug launcher, F12 panel, test helper) is open;
   - the pointer is inside the window and not over a clickable UI Toolkit element (`panel.Pick`);
   - no camera mode holds the mouse: **Free** never offers click-to-move; **Third** and **First person** do not accept mouse clicks while the mouse is locked for looking (`Cursor.lockState == CursorLockMode.Locked`). One-finger touch taps and unlocked pointers still work, and any active walk steers accurately in **Game**, **Third person**, and **First person**.
2. **Click take-over (`GameInput.BeforeMousePoll` / `WithholdLeftMouse`).** The game's field logic does not consume mouse clicks (mouse input in `FFX.exe` only serves PC screens and the game's own free camera), and FFXU additionally withholds mouse button 0 before `GameInput.MousePoll` forwards it so a field click never reaches `ffxu_mouse_input`.
3. **Ray cast (`WalkMeshNav.Raycast`).** The walk mesh for the current room is parsed off the main thread (reusing `MapView`'s `WalkMesh` when available) and cached in Unity space. The pointer ray tests every open (`!Blocked`, i.e., kind != 1 and != 14) triangle and picks the nearest hit. If the ray hits a blocked triangle or misses open floor near the room's height, it snaps to the nearest open point within 24 units (pulled slightly inward); clicks far off the mesh or into the sky do nothing.
4. **Pathfinding (`WalkMeshNav.FindPath`).** A* over the open triangle adjacency graph finds the shortest corridor (never entering blocked triangles), and Simple Stupid Funnel string-pulling (with a small inward portal clearance clamped to 20% of portal width) produces straight-line corner waypoints. Scratch buffers are reused so repeated queries (including click-and-drag re-aiming) allocate nothing.
5. **Analog steering (`ClickToMoveMath.StickForWaypoint` + `GameInput.SyntheticStick`).** Each frame the controller computes a smooth unit stick vector toward the next corner in the **active camera's** ground frame and writes `GameInput.SyntheticStick`. `GameInput.PadPoll` merges it into pad 0 (any real pad input wins) and then applies `GameInput.Turn`, so walking works identically in Game, Third, and First person. On Linux/Windows without a physical controller connected at boot, `Bridge::put_pad` announces `WM_DEVICECHANGE` (`DBT_DEVICEARRIVAL`) once on connect so `Phyre_PFramework_PInput_Update` enumerates pad 0 and reads the analog stick.
6. **Destination marker (`WalkMarker`).** A small ground ring (`FfxuWalkMarker.shader`) sits at the destination (restrained golden-white marker in Classic; luminous aqua/gold ring with subtle ripple in Remastered) and hides on arrival or cancel. Holding the left mouse button drags and continuously re-aims the walk.
7. **Cancel & stuck rules (`ClickToMoveMath.CheckCancel`).** Any real key press, pad stick movement, pad button/trigger, menu opening, loss of player control, room change, Free camera, or the stuck rule cancels the walk and zeroes `GameInput.SyntheticStick`. Stuck (`ClickToMoveMath.WalkProgress`, lane B244) is 1.1 s (`StuckSeconds`) without `ProgressDistance` of movement, as before, or `CirclingSeconds` (3.3 s) without coming `ProgressDistance` closer to the walk's current corner: a leader that goes on moving round a standing character makes no progress toward it. A walk so ends, arrived or stuck, near any standing character; before, it could circle for good. A corner a character keeps the leader from is passed first, once the leader settles (next section), so only a walk whose goal is kept ends stuck that way.

## A corner a standing character keeps the leader from (lane B244)

The game keeps the leader out of a circle about a standing character (8.5 units about Auron in the Great Hall), and the walk steps aside from `AvoidRadius` (9.5). A path corner inside that circle is reached no closer than the circle allows, which can be more than `CornerRadius` (4.5): the hall's, 3.8 units from Auron, at 4.7. Such a corner is kept from the moment the leader is as close to it as the avoid circle allows (`ClickToMoveMath.CornerKeptAway`: `AvoidRadius` less the corner's distance to the character) and counts as passed once the leader has settled (`WalkProgress.Settled`: for `StuckSeconds` it has neither moved `ProgressDistance` nor come `CloserDistance` closer than it has ever been; the review of lane B244), and one `ffx click-move: corner N ... is kept by actor S: passed ...` line is logged (`ClickToMoveController.AdvanceCorners`). Not at once, while the leader still comes closer to the corner: the game's circle about a character is that character's own and can be narrower than the avoid radius, which leaves such a corner reachable. Passed at once, the walk cut corners a character stood by, and some ended stuck against a wall that the rule of before brought home. After a kept corner both measures start afresh, so a leader that stopped gets its `StuckSeconds` to walk on. A corner with no character within `AvoidRadius` less `CornerRadius` of it is passed only by reaching it, as before, and the walk's goal is never passed that way. The leader's own talk target does not keep a corner from it. A character the game keeps the leader further from than the avoid radius leaves the corner unreachable: the walk then ends stuck by the rule above.

## Click to talk or examine

- **Live Atel talk targets (`ffxu_talk_targets`, `native/ffx-unity-core/src/talk_targets.rs`).** Read-only query of `g_ScriptContext` returning active talkable workers (types 1 Actor, 2 LineTrigger, 3 BoxTrigger with `+0xab` bit 0 set and Actor visibility flags matching `Atel_CheckTouchTalk_00866980`), along with their `Actor.Slot`, position, talk reach (`ctrl+0x1f0 + move+0x40`), height band, and facing tolerance.
- **Hover feedback (`TalkHoverOutline`).** Hovering a talkable actor draws a soft screen-space outline (reusing `TargetOutline`) and switches to a subtle talk cursor; hovering a non-actor examine trigger shows a ground ring.
- **Walk, face, confirm.** Clicking a talkable target walks to an approach point inside its talk reach, turns the standing leader to face it via `FfxGame.SetPlayerHeading`, checks `ClickToMoveMath.PredictTalkWinner` against all active talk targets, and sends one Confirm press (`TapUpdates(ConfirmAction, 2)`) only when the game's own check would pick the clicked worker (`ClickToMoveMath.ConfirmTalk`). Confirm starts whatever the game picks, so when another worker (or none) would win from there the click is refused: no Confirm, a log line, and the walk stops with `TalkRefused`.

## Held props belong to their holder (lanes B99, B108)

A weapon or prop a character holds (Kilika's workers' hammers, a guard's spear) is a character of its own in the
game (`Actor.Parent` is the holder's slot, `ParentBone` the hand). `ClickToMoveMath.HolderOf` delegates to the shared
`ActorGroup.HolderOf` rule, and `TalkHoverOutline.SetHover` uses `StateView3D.GroupRenderers` so field hover, battle
outlines, and CTB avatars all follow one rule.

- **Hover** outlines the holder with every prop it holds (`TalkHoverOutline.SetHover` with the room's actors).
- **Click** picks the holder: its pick box takes in the props it holds. A prop's own talk worker is never a target
  (`ClickToMoveMath.IsPropTarget`): its place is where the game made the prop, not the hand. A click on a prop whose
  holder nobody can talk to is a floor click there.
- Every click logs one line of what it resolved to (`ffx click-move: click at (x,y) picked worker ...`, `... on the
  floor at ...`, or `... hit nothing to talk to and no floor: no walk`).
- `--old-prop-click` keeps B70's picking (for before pictures). `--selftest-click-props` (with `--loadpack=` or
  `--devsave=`, `--assume-focus`, `[--clip]`, `[--click-props-expect=any]`) lists the room's characters and talk
  targets, hovers and clicks the first held prop on screen, and fails unless the click resolves to its holder.

## Idle cost

When no walk is active and the pointer does not move, `ClickToMoveController.LateUpdate` exits after cheap boolean checks with zero allocations, zero ray casts, zero render passes, and zero native calls.

## Checks

- EditMode tests: `Tests/EditMode/ClickToMoveTests.cs` (corridor, L-turn, blocked-middle obstacle avoidance, ray hits and near-floor snap, camera-turn stick invariance across Game/Third/First, cancel rules, pointer gating, talk-winner prediction, and lane B244's: a walk run frame by frame on the math's rules (a kept corner is passed and the walk arrives; a wider circle ends it stuck; an ordinary detour still arrives by its corner; a corner the leader still comes closer to is not passed as kept, the review of lane B244), a circling leader is stuck and is settled first, and the rule for one that stops or turns round).
- Live self-test: `--selftest-click-move --devsave=7 --assume-focus [--click-move-dir=DIR] [--clip] [--click-move-cost=S]` (see `docs/dev-tools.md`).
