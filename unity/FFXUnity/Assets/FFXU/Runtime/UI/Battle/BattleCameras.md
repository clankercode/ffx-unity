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
is called or dismissed. In Besaid (`bsil07_00`, battles 4 and 6) the switch tests ten ids (8-17) and has nine
shots: the party's default, seven single aeon ids and one shot shared by 15, 16 and 17. Across the files, an idle entry sets 0 (170 files: a polar shot only), 1-6, or
7-9 (465 files) shots.

So **the cameras a battle has** are the shots of its formation's idle switch: the default and each case's target,
cases with one target counted once, in the order the switch tests them (the default first). That is the list FFXU
offers. They were made for the field the formation stands on, so every one frames the same battle: the aeon shots
just stand where an aeon's battle is seen from.

## How FFXU reads the list and the current one (step 2)

A native module (`native/ffx-unity-core/src/battle_cameras.rs`, C-ABI `ffxu_battle_cameras`) reads, at the
frame boundary, without writing anything:

- the formation file: script record 1's file (`0x0112a984` + 0x20, `+0x10`), its handler table (section 1) for
  signal 0: the worker and the entries of `0x18`, `0x19`, `0x1c`;
- that worker's idle entry, decoded with `ffx_script` from section 0 (the same decoder the CLI's `script disasm`
  uses): the switch's cases (id, target), the default target, and per target the shot's eye, look-at, roll and
  depth constants;
- the current shot: the case the live `ActorGetId(-5)` falls into, and the camera in use (`g_Camera`'s current
  request, the eye and look-at, `MsCameraGetPosNow`).

The list is read once per battle (the formation file doesn't change in a battle) and keyed by the battle id
(`Native_BtlGetBattleId`). C# gets the count, the current index and each shot's name (`default`, `aeon 8`,
...). `--battle-camera-trace` logs the list once per battle and every change of the current shot.

## How a pick is applied and held (step 3)

The pick is made through the read the game already does, so the game's own code sets the shot:

- Two chained hooks (`Table::chain`). One on `MsAtelRequestCamera` (`0x00797bc0`) marks the main thread "inside
  an idle request" while a request for `0x18`, `0x19` or `0x1c` runs. Every caller passes `flags` 1, so the
  entry runs inside that call, and the idle entries have no wait. The other, on `Native_ActorGetId`
  (`0x007a6a80`), returns the picked case's id only inside such a request, when the selector is -5 and the
  worker is the formation's camera worker. `ActorGetId(-5)` is called in 715 places across the files, in monster
  AI and other entries too, and all of those pass through untouched. For the default shot it returns an id that
  no case tests. Without a pick, both hooks are pass-throughs, so the game runs as before.
- To show a pick at once while the game waits, FFXU asks for the idle camera again at the frame boundary
  (`MsAtelRequestCamera(0, 0xff, 0x1c, 0xffff, 0, 1, 0, 0)`). It asks only when the game would accept it and
  nothing else is on screen: in battle, no camera lock or script camera (`0x0112a8fe`, `0x0112a8e4`), no effect
  camera, no command started or queued (`0x0112ca0f`, the command cue count), and no message window.
- **Held:** while an action plays, the game requests the action's own cameras (other numbers, other entries), and
  the hook leaves them alone. When the action ends, the game's own `0x1c` runs the idle entry again, and the hook
  makes it pick the held shot. So the pick returns after every action with no work from FFXU.
- **Auto:** clears the pick. The hook passes through, and FFXU asks for `0x1c` once at the next idle boundary, so
  the game's own shot is back at once. From then on, the game runs exactly as it does without FFXU.
- **Reset to auto:** a new battle (another battle id or record-1 file), the battle's end (status leaving the
  battle), and a party swap (the battle party changes).
- **Ease or cut:** the game's idle changes cut (`CamFocusCut` and `CamMoveFinish`, then fixed positions), and a
  pick goes through the same code, so it cuts the same way. FFXU's drawn camera follows the game's (the cut limits
  of lane B27/B36 draw it as a cut, never a 30 Hz step).

## The toolbar (step 4)

Settings › Battle › "Battle camera controls" (Off by default). With it on, a small indicator sits at the top
middle of the battle view. Hovering or clicking it opens a slim bar with previous, next, "Camera N / M" and Auto.
There are pad and keyboard keys to step (`GameInput`, with defaults). It hides during message windows, cutscenes
and while nothing can be picked (the list is empty or has one shot), and it never takes the command window's keys.
With the setting Off, nothing is read for the bar, nothing is written to the game and no bar is drawn.

## Limits

- 22 formation files have no idle entry of this shape (no `0x1c`, or a split entry). There FFXU offers nothing
  (the indicator says "no cameras").
- A shot meant for an aeon is used with the party on the field: its framing was made for that field, so it shows
  the battle, though not always centred on the party.
- The game's action cameras (`system_01`, magic files) are not in the list. They animate and depend on the actor
  and target, so they aren't idle views.
