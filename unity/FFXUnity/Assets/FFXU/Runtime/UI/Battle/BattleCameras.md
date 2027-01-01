# Battle cameras (lane B52): what the game does and how FFXU picks one

The owner asked for a list of the battle's "ambient" cameras, the ones the game shows while nobody acts, with a
picker. This note says what the game actually does, which cameras a battle has, and how FFXU reads, applies, holds
and hands back a pick.

## How the game chooses the battle camera

The battle code never moves the camera itself. It asks the battle's scripts for a camera by number:
`MsAtelRequestCamera(i, monster, a, b, show, flags, actor, &same)` (`0x00797bc0`) queues request `a` (and `b`)
as signal 0 for the formation file (script record 1), the acting monster's file and `system_01` (record 0), in
that order, and `MsAtelRequestExe` (`0x00797d50`) runs the first file whose handler table (section 1) has an
entry for that number. With `flags` 1 (every caller), the entry runs at once, inside the call, up to its first
wait. The numbers that matter here:

| Number | Asked for by | When |
|---|---|---|
| `0x18` | `MsBtlReadManage` step `0xa` | the battle's first view |
| `0x19` | `MsSetBtlTarget` (`0x00792de0`) | the target window moves |
| `0x1c` | `MsEffectCameraEnd` (`0x00787760`), the damage end (`MsDamageEnd`), the command parse | a command has played: back to waiting |
| `0x3d`, `0x46`, `0x3f`, magic `0x41`/`0x44`/`0x47`/`0x4a` | `MsParseCommand`, `MsDeath`, `MsAtelRequestMagicCamera` | an action, a death, a spell or summon: `system_01` and the magic files |
| `0x42`-`0x45` | the battle end (`0x00791b88`) | victory, escape, defeat |

`0x3e` (a turn starts) and `0x84` (`MsResetBtlTarget`) have no entry in any file, so they change nothing.

**There is no idle cycle.** Of the 692 formation files, 672 handle `0x18`, `0x19` and `0x1c`, and in 670 of
them the three are labels of one shared entry, in the formation's camera worker (the worker of signal 0 in its
handler table). That entry:

1. finishes any move (`Native_CamMoveFinish`, `0x6016`) and cuts the focus (`Native_CamFocusCut`, `0x6034`);
2. reads `Native_ActorGetId(-5)` (`0x7021`, `0x007a6a80`): the id (`+0xe`) of the lowest present actor
   (`Battle_FirstSelectedActor`, `0x007947f0`, selector -5);
3. switches on that id (`pushimm N`, `pushb`, `eq`, `popa_jnz`): a case per aeon (ids 8-17), several cases
   often sharing one shot, and a default for the party;
4. sets one static shot: `Native_BtlSetPadOrientation` (`0x7099`, the target keys' layout), the look-at
   (`Native_CamRefSetPos`, `0x6020`) and the eye (`Native_CamSetPos`, `0x6002`, or `Native_CamSetPolar` in about
   200 files), the roll (`0x603a`) and the screen depth (`0x603b`).

No entry calls a random native or a camera move, and nothing re-requests the camera while the game waits for a
command. The view the player sees "between turns" is that one shot, until an action camera takes over, and the
next `0x1c` brings it back. Within one battle, the shot changes only when the first present actor changes: an aeon
is called or dismissed. One shot of a battle may also stand alone as its own entry: Besaid's (`bsil07_00`) has an
opening entry that cuts to a far point and eases into the default shot while the battle loads.

So **the cameras a battle has** are the shots of its formation's idle switch: each case's target, cases with one
target counted once, in the order the switch tests them, and the party's default last. That is the list FFXU offers,
each named for who it was made for (the case's actor: Valefor, Yojimbo, Ifrit, ...; the default "Party"). They stand
on the field the formation fights on: the party's shot frames the party, and an aeon's stands where that aeon's
battle is seen from. In Besaid (`bsil07_00`, battles 4 and 6) the switch tests ten ids (8-17) and has nine shots:
Valefor, Yojimbo, Ifrit, Ixion, Shiva, Bahamut, Anima, the Magus Sisters (15, 16 and 17 share one) and Party.
Across the files, an idle entry sets 0 (170 files: a polar shot only), 1-6, or 7-9 (465 files) shots.

## How FFXU reads the list and the current camera

A native module (`native/ffx-unity-core/src/battle_cameras.rs`, C-ABI `ffxu_battle_cameras`, header
`native/include/ffx_unity_battle_cameras.h`) runs at the game thread's frame boundary. It works only for a reader:
nothing is read, called or written after four seconds (120 frame boundaries) without the wire form being asked
for, so with the toolbar's setting off and no trace the game runs as without FFXU. For a reader it reads:

- the formation file: the battle event script (`SCENE_SCRIPT`, `0x0112a9ac`, the formation file's section 0) and
  its handler table (`SECTION1`, `0x0112a9b4`): signal 0's worker and the entry of camera `0x1c`. Both are read in
  their own pieces, and the read is tried again while a battle is still loading;
- that entry, decoded with `ffx_script` (the decoder the CLI's `script disasm` uses): the switch's cases (id,
  target), the default target, and the place where the entry asks for the actor's id;
- the game's own shot: the case the live `ActorGetId(-5)` falls into (the lowest present actor's id);
- the live camera (`g_Camera`): its eye and look-at, and whether it has a move under way (`Cam_IsMoving`).

**Which shot is showing** needs no camera maths. Where each shot puts the camera is *learned* from the live camera
while the game waits: right after FFXU's own idle request (the entry has just run, so the shot showing is the one
held, once the camera has stood still for six frames), and from any camera that stands still for two seconds with
the command window open, nothing running and no move under way. The shot showing is the one whose place is within a
unit of the live eye; anything else (an action's camera, a shot not seen yet) is "none". This works for the polar
shots too. The module reports the list (id, label, place), the game's own shot, FFXU's pick, the shot showing, the
eye and counters (writes, restores, requests) in one record ("FXBC", 80 bytes and 24 a shot); C# reads it in
`Runtime/UI/Battle/BattleCameras.cs` with `--battle-camera-trace`, which logs each battle's list once and every
change of the shot showing.

## How a pick is applied and held

The pick is made through the read the game already does, so the game's own code sets the shot. A pick **rewrites
the six bytes** at the place the idle entry asks for the actor's id, `pushimm -5; func 0x7021` (`ae fb ff b5 21 70`),
to `pushimm <id>` and three `nop`s (the `func`'s bytes): `popb` then takes the id as `ActorGetId` would have left
it, and the switch takes the picked case. For the default the id is one no case tests. The six original bytes are
put back for auto, and nothing is written unless the bytes there are the original ones or FFXU's own (a script
someone else changed is left alone).

Hooks were tried first and do not work here: the host's `Table::chain` hooks only see calls routed through the
function table, and in the port the interpreter and the battle code call `ms_atel_request_camera` and the natives
directly (`native::find`), so a hook on `MsAtelRequestCamera` or `Native_ActorGetId` never fires.

- **At once:** a pick is written at the next frame boundary, but the game only shows it when it next runs the idle
  entry. So the boundary also asks the game for its idle camera once, with the game's own request
  (`MsAtelRequestCamera(0, 0xff, 0x1c, 0xffff, 0, 1, 0, 0)`, as `MsBtlReadManage` makes it), and only when the game
  is waiting for a command: in battle, the command window open, and no camera lock, script camera, effect camera,
  command, queued command or message window. Until then the pick waits (the toolbar shows it pending), and the
  game's next own `0x1c` shows it anyway.
- **Held:** while an action plays, the game requests the action's own cameras (other numbers, other entries), which
  the rewritten bytes do not touch. When the action ends, the game's own `0x1c` runs the idle entry again, and the
  switch takes the held shot. So the pick returns after every action with no work from FFXU.
- **Auto:** clears the pick and puts the game's bytes back; one idle request then brings the game's own shot back at
  once. From then on, the game runs exactly as it does without FFXU.
- **Reset to auto:** a new battle (another script block), the battle's end (the block is gone, so nothing is put
  back: the file is unloaded with the battle), a party swap (the battle party changes), and a reader that stops
  reading for four seconds with a pick held (the setting switched off, a view that no longer draws): the site is put
  back and the game's own shot asked for once more before the module sleeps, so the game never keeps FFXU's shot
  without somebody looking.
- **Ease or cut:** the game's idle changes are cuts (`CamMoveFinish`, `CamFocusCut`, then fixed positions), and a
  pick goes through the same code, so it cuts the same way. FFXU's drawn camera follows the game's (lane B27/B36
  draw a cut as a cut, never a 30 Hz step), and the game's own eased moves (a battle's opening) are untouched.

It is checked against the game itself (`native/ffx-unity-core/tests/battle_cameras.rs`, Besaid battle 6): the list
is read, every one of the eight picks shows at its own place, a command's own camera takes over and the pick is
back when it ends, auto returns the game's own view, and a reader that stops reading gets the game's own view back
without asking.

## The toolbar

Settings › Game › "Battle camera controls" (Off by default; `--battle-cameras=on|off` for a run, and
`--selftest-battle-cameras` turns it on for its check). The brief names a Settings › Battle page; the game's Settings has
none, so the row sits on the Game page with the other battle rules.

- **The indicator.** With the setting on, a small tab hangs from the top middle of a battle once its list is read and a
  camera of the list shows: "Camera 3 / 9", or "Camera · auto". Hovering it, or clicking it, opens a slim bar under it:
  previous (◀), "3 / 9   Ifrit" (the camera's number of the total, and who it was made for: Party, Valefor, Ifrit, Ixion,
  Shiva, Bahamut, Anima, Yojimbo, the Magus Sisters), next (▶, with the key that does the same and the pad's L3 as key
  caps) and Auto. The bar closes 0.6 s after the pointer leaves it unless a click on the indicator pinned it (a second
  click unpins it).
- **Stepping.** "." steps forward (Settings › Controls, "Battle camera: next", rebindable there) and the pad's L3 does
  the same; the bar's first button steps back. A step walks the list round, and past its last camera back to auto.
- **Hidden.** Nothing is drawn while the setting is off; the battle has no list (below); a message window or the status
  line ("Stole Grenade!") is on; one of the game's menus or the PC menu is open; the battle ends; or an action's own
  camera is on with nothing picked (a cutscene too). A pick held stays listed through an action, with "…" while its
  request waits for the game to be idle.
- **The command window keeps its keys.** The step key is FFXU's own (lane B54's table: always withheld from the game,
  and no game action can be bound to it), and the game's default table binds nothing to it. The pad's L3 is unbound in
  the game. The toolbar sends the game nothing: a step only asks the native side for a camera.
- **Off is as without FFXU.** With the setting off nothing is read (the native module sleeps without a reader), nothing
  is written and no toolbar is drawn; the step key does nothing.
- **The free camera** (lanes B497/B528). With "Battle camera controls" on, F ("Free camera on / off" on
  Settings › Controls) gives the battle's camera to the player, starting where the battle's camera stands: the
  mouse looks, WASD move, Q/E go down/up, Shift is faster (the field's Free camera's code). There is no separate
  "Battle free camera" setting any more (lane B528 dropped it; an old settings file's field is unread, and
  `--battle-free-camera=off` still forces it off for a run, and counts only with these controls, as before). The
  bar's **Free** button does exactly what F does (CameraModes has one rule for the key, and the button asks it), by
  mouse: like the bar's other buttons it takes no keyboard focus, so nothing of the bar is clicked by the confirm
  key or the pad; the key cap on it names the keyboard's way. It is lit while Free is on and follows a rebind. F
  refused (the controls off, or the run started with `--battle-free-camera=off`) says why in a short line, never
  silently. While these controls are on, the keys, the mouse and the pad reach
  neither the game nor the battle's menus, the battle runs on (F never pauses a battle; P pauses and resumes it while
  the camera is free, as in the field), and a toast under the top bar says "[F] Battle free
  camera controls on: F to turn off". F again gives the controls back: the camera stays where it was left and the menus
  work as before. The indicator says "Camera · free" and the bar's name "Free · Auto to go
  back": a step, a pick or Auto (or the step key) returns to the battle's cameras. The results, a game over or leaving
  the battle drop it; the next battle starts on the battle's cameras. It is drawn as the Free mode is: the effects'
  cull bypass and the drawn camera's matrix for camera-attached effects, and the KO framing (which moves only the
  battle's own camera) stays out of it. Live check: `--selftest-battle-free-camera` (`BattleFreeCameraSelfTest`,
  docs/dev-tools.md).

## The check

`--selftest-battle-cameras --devsave=7 --battle=6,0,0` (`BattleCameraSelfTest.cs`; the flag turns the toolbar on for the
run) plays it on the game:

1. **Learn:** steps through every camera and checks each shows, and that the toolbar says which one is on. The first
   step comes from the key and the second from the pad's L3, each pressed on a device the check adds (the toolbar's own
   check each frame has to read it, as it does for a player); the rest from the toolbar's own step.
2. **Verify:** steps round again (auto, then every camera). Every place is known by now, so each shot is checked against
   where it was learned, by the module, by the state API's camera and by the camera the scene draws: the game's camera
   follows, and moved as the game's did.
3. **Attack:** holds the last camera, attacks a fiend (the battle view's own walk aims at it) and checks the attack's own
   camera takes over, the pick is held all through it, and the camera is back when the attack ends.
4. **Auto:** asks for auto and checks the game's bytes went back once (the module's restore count), the toolbar reads
   "Camera · auto" and the game's own camera is where it stood when the battle began; then that a step works again.

`--camera-shots=DIR` saves a picture of each camera and of the toolbar open; `--camera-clip=DIR` records every frame at
60 fps from the first step to the end. The module's word is a frame ahead of the snapshot at a cut, so the game's and the
scene's cameras are judged, and each picture taken, after each shot has shown for 0.4 s, not at the instant it appears (a
screenshot of that frame was black once, with the scene not drawn yet; the recorded frames around it never were).
`--battle-camera-trace` logs the list and every change of the shot showing.

The check keeps the Input System listening while it runs (its `backgroundBehavior` set to IgnoreFocus, put back at the
end). On a shared desktop another player's window can take the focus from the check's, and the Input System switches its
devices off in the background, so the key and the L3 the check presses would never arrive (it did fail that way once).

**The cost** (`--camera-cost=SECONDS` instead of the flag, and without `--battle-cameras`: it switches the setting
itself). In one battle that waits for a command, four phases (the setting off, on, on with the bar open, off again),
each measured SECONDS with the frames uncapped, since a capped frame's sleep hides a cost. Each phase logs the main
thread's work (its time less its waits: the limiter's sleep and the present waits), the render thread's and the GPU's,
each as mean, p95 and p99, with the time between frames beside them (`ffx camera-cost: ...`), then the toolbar's own
code is timed on its own, per update and per frame, off and on. Run it on x-left with `--exclusive` and cite the run's
`GPU during the run` line. With the setting off nothing is read: the HUD asks the game only for what it asked before.

The check is never paced by the background rules (lane B61), since it sets its own frame rate; without `--assume-focus`
another window's taking the focus would otherwise cap its frames at 30 a second.

Nothing is made per update or per boundary while the setting is on (the rule is no allocation in a steady state): the
shots keep their objects and are read again in place, the battle's name is decoded only when its bytes change, and the
native state is worked on where it lies. Before that a read made eleven objects, 528 B. Measured in Besaid 6 on x-left
with the GPU held alone (1861×1024; others 2.5% of the GPU on average, 3.5% at most; shader clock 800-815 MHz; box CPU
29% on average, 36% at most): the toolbar's own code 1.0 µs per update and 0.03 µs per frame, 0 B (off: 0.1 µs and
0.003 µs); the frame's work is the same within the spread of the two off phases, main thread 2.98 ms off against
2.99 ms on and 2.93 ms with the bar open, render thread 0.89 against 0.88 and 0.90 ms, GPU 2.43 against 2.42 and
2.43 ms (means; the p95s alike too: 5.4-5.6, 1.2 and 2.5 ms). The game thread as well (`--selftest-host-cost`): its
observers at the boundary took 0.45 ms with the setting off and with it on, at the game's 30 updates a second.

## A duel's camera (lane B624)

The game's battle has one idle shot for its party, and on the duel ground (`nagi00_a`) that shot stands behind team A. So
both players of a duel saw it from team A's side, and the shot never moved: whoever ran to a target, was thrown or fell
outside it was not seen until the next turn or at all. `Runtime/Cameras/DuelFraming.cs` draws a duel with a camera of its
own instead.

- **Behind the own team.** It stands behind the viewer's team (`BattleSides.ViewerTeam`; who only watches sees it as team A
  does), 38 degrees to the side of the line between the teams (there nobody hides anybody), tilted 9 degrees down. The line is taken where the six stand
  before the first turn and kept for the duel: the view glides, and never turns.
- **Everybody in the picture.** Each frame it takes the place nearest to the field that has every fighter (feet, head, and
  a leaping one's height) and every part of a ragdoll inside the part of the picture the panels leave free (`Comfort`), and
  glides there: 0.22 s out, 0.8 s back in. Nobody is ever let out of `Limit`, however fast: then the camera is carried along
  in the same frame. So an attack, a throw and a KO are followed while they happen.
- **Limits.** Nobody is followed farther than 130 units from the middle of the field or higher than 70, so that one thrown
  out of the battle does not take the camera along. The camera comes no nearer than 45 units to anybody.
- **What goes before it:** the free camera (F), a camera picked on the toolbar, a check's close-up. The toolbar says
  "Camera · auto" while it draws. The KO framing below rests in a duel. It also draws in place of the game's action cameras.
- **Only a drawing.** It reads the snapshot and the ragdolls and sets the Unity camera; it calls nothing native. The other
  own cameras switch the effects' cull bypass on (`vfx_cull.rs`), and this one must not: a culled effect program that runs
  draws random numbers, and the two games of a duel, seen from two sides, would not run the same ones. So a field effect the
  game culls for its own camera stays culled, and effects attached to the camera keep the game's.
- **For a run:** `--duel-camera=off` leaves the game's camera; `--duel-camera-trace` logs, for each action and each wait
  between, the least room anybody had to the picture's edge (`least room`, 1 the middle, 0 the edge);
  `--duel-camera-shots=DIR` saves what is drawn four times a second (DIR in the data folder). With two players:
  `tools/mp-pair.sh --two --duel --devsave 109`.

## Keeping a KO'd body in view (lane B425)

When a KO'd fighter's ragdoll lies out of the picture, the drawn camera steps back along its own view, and then
widens if it must, to keep every part of every lying body in frame (`Runtime/Cameras/KoFraming.cs`).

- **Only FFXU's own shot.** It acts only while the battle shows one of its idle shots: the camera record is valid,
  the live eye stands at a learned shot's place (`Showing` ≥ 0), nothing moves it (`Moving`, `Pending`), no action
  plays (`BattleView.ActingActor`), the drawn camera is the game's (not First or Third person) and no close-up is
  set. As soon as the game moves its camera (an action, a script, a summon), the framing lets go of it at once.
  It never writes to the game. It changes only the drawn Unity camera, after `StateView3D` set it from the game.
- **Limits:** at most 3 body sizes back (about 5 m), then at most 15° wider and never past 75°. It eases in at
  3/s and out at 6/s. A body still out of frame at both limits gets the limits (`Reachable` false).
- **The fit** (`KoFraming.Fit`) works on the game's own off-centre frustum terms (`m00`, `m02`, `m11`, `m12`), so the
  game's shift is kept. Every capsule's two ends are kept 8% of the frame in from its edges. It steps back first;
  if that is not enough, it searches for the smallest widening that needs no more than the most step back.
- **The HUD covers part of the frame.** The bottom-anchored battle panels (command menu, its tabs and help line,
  the party's HP panel; `BattleHudView.CollectKeepOuts`, direction Up) count as covered corners. A body under one
  is out of view, so the shot steps back until it clears the corner by the same 8% margin. Build 198's census
  stills showed KO'd Yuna and Lulu whole inside the frame but under the command menu.
- **Effects:** while it moves the camera, `StateView3D.IsGameCameraActive` is false, so effects that need the game's
  own camera use their fallback for those frames.
- **Cost:** nothing runs unless the setting is on, a battle is shown and a body lies. Then it gathers up to 64
  capsule ends and does one fit a frame. It allocates nothing.
- **Setting:** "Keep KO'd fighters in view" (Game page, on by default), `--ko-framing=on|off` for a run. The HUD reads
  the battle's idle cameras while a body lies so the framing can tell which shot is showing.
- **Check:** `--selftest-ragdolls --ragdoll-census` logs, for each fall, whether the whole body is seen (in the drawn
  frame and clear of the HUD's panels) and the framing's state. On the battle's own shot, with the framing on and
  the body within its limits, an unseen body fails the run. `--ragdoll-shove=N` throws each drawing-only KO sideways (N body sizes a second) so it
  lands out of the shot (docs/dev-tools.md, "Ragdoll check").

## Limits

- 22 formation files have no idle entry of this shape (no `0x1c`, or a split entry). There FFXU offers nothing: no
  indicator is drawn.
- A shot meant for an aeon is used with the party on the field. Its framing was made for that field: in the two
  battles checked (Besaid 6, Garuda 8) all nine shots draw the field and the battlers, though the party is small in
  the wide ones. Other fields are not checked one by one.
- The game's action cameras (`system_01`, magic files) are not in the list. They animate and depend on the actor
  and target, so they aren't idle views.
