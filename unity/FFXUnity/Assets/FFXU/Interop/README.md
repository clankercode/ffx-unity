# FFXU.Interop

`FfxGame` is the managed face of the ABI. Refer to `native/include/ffx_unity.h`
and its area headers for argument and wire-format definitions. `GameHost`
owns the instance; other Unity code calls `GameHost.Instance?.Game` from the
main thread. The constructor checks ABI v3 and reads the library version. The
platform can boot only once per process. `Stop` consumes the handle even on timeout. It waits at most two seconds;
`false` means a native thread may remain until process exit. In the Unity editor,
leaving Play mode or reloading assemblies releases input and disconnects
audio but retains the native game. The next Play resumes the live game and
keeps its original game and documents directories; restart the editor for a
fresh boot or to change directories. Editor shutdown stops the game.

`SetPaused` parks at a published native frame boundary; `IsPaused` acknowledges
that the park has been reached. `Step(n)` permits exactly `n` updates, then the
game parks again. Real time and native workers keep running during the park;
the frontend owns menu audio ducking. The parked time is taken out of the
game's own pacing (the limiter and the update's step), so the updates after a
park or a step run one frame each, with no catch-up. A voice-synced cut scene
still catches up with its voice, which kept playing. A queued debugger menu
job can permit one update without releasing the pause. Requests (developer
save, battle, party) queued while parked are dispatched after the park ends.

`SetFast` uncaps native updates and mutes audio without stopping snapshot publication.
Use it behind a skipping screen: Unity decides whether to present the snapshots.

`PadState` must advance its packet number whenever an input changes.
`GetPadVibration` reads the low- and high-frequency XInput motor speeds as
unsigned 16-bit values (zero for a disconnected slot). `GameInput` stops the
motors while the game is parked or input is captured.

Only `AudioPull` may be called on the audio thread. `GameAudio` detaches the
source before the host disposes the game, and the wrapper excludes an in-flight
pull from native stop without blocking a callback. Unity's DSP asks for
48 kHz stereo, but the output device's rate and layout win on the desktop:
`GameAudio` then resamples the mix (`AudioResampler`, linear, no allocation
on the audio thread) and puts it on the front pair.

`NativeMethods` imports `ffx_unity_core` with C calling conventions and
explicit UTF-8 inputs. Unity loads `libffx_unity_core.so` on Linux and
`ffx_unity_core.dll` on Windows. Text output is copied from a rented buffer;
positive sizes exclude the NUL, so a size at least as large as the capacity
triggers a pooled retry. Negative returns produce managed errors. Held binary
results are copied before the next ABI call and no pointer crosses the public
boundary. Pass reusable arrays to `SnapshotsHeld`, `EffectDrawsInto`, and
`ClothInto`; consume only the returned lengths. Convenience methods for
infrequent asset fetches return exact-sized copies.

The topology overload of `EffectDrawsInto` copies unchanged FXDR and one
parallel topology byte per draw from a single held call. Byte 1 means indexed
lines; 0 retains the legacy triangle path. A topology length of -1 means the
running ABI 3 plugin predates this additive export.

Unity 6000.3's .NET Standard 2.1 Mono player does not ship `System.Text.Json`
(the editor tools' copies are not player references). Fixed-schema ABI JSON
uses `JsonUtility` with serializable DTOs, wrapping top-level arrays in an
object. The catalogue/map/Flash draw methods keep their wire JSON for their
views: these include arbitrary language/path keys or variant-typed data that
`JsonUtility` cannot represent directly. Flash render output is a painter
command stream, not an image. Snapshot contents are the binary `FFXU.Api`
wire format; only timing metadata is JSON.

`GameStateView.Current` and `Previous` are recycled, as is the `Actors()`
list; do not keep them indefinitely or use reference identity for long-lived
caches. Check `Decoded` for changes, and respect `Cut` when interpolating.
`Camera()`, `FieldTransform()`, and `FieldPoint()` already return Unity
space; for raw render-space geometry use `FFXU.Gd.Space`. glTFast imports
already mirrored and must not be converted again.

`ImportMovie` extracts a named stock WebM to the classic cache on a worker,
without using the live game handle; its task faults with the native reason
(library not open, invalid name, not in the archive). `ImportMovieWatched`
(lane B226) is the same read under a number of `NextMovieAsk`: `MovieRead`
tells how it goes on (bytes read and of how many, block by block, 64 KiB at a
time; whole at once for a file already in the cache) and `CancelMovieRead`
ends it, after which its ask fails with "cancelled". Every stock movie read,
watched or not, is registered by its file (lane B229): never two reads of one
file at a time. A watched ask for a movie another read is still copying fails
at once ("already being read"); an unwatched `ImportMovie` waits up to 30 s
(lane B234) for that read to end, then goes on or fails ("timed out waiting for
another read").
`MovieRead` also tells how many stock movie reads are going on and the most
there have been at once. `RequestMovieSkip`
takes the movie's player and open (`MovieEvent.seq`): from the call the
movie's sound is silenced and its queued mix dropped, and the game thread
runs the game's own armed-skip writes once the movie has shown frame 2 (the
seek is a stub in ffx-rust: the scripts see the end and tear the player
down). `MovieState` reports the skip's progress (`skip_pending`,
`skip_rejected`, updates after the press). `SetAudioVolume` sets the
player's own levels. None of these operate on the Flash opening.

`TextureRequest` queues decode work on a two-worker pool and returns at once;
`false` (no finished result follows) means the archive is not open, the kind
or a string is invalid, or no worker could start.

`TextureAnimationsInto` (`ffxu_texture_animations`, `FfxGame.TexAnim.cs`)
copies the frame each of the map's texture animations shows, as of the update
given (the snapshot drawn), into a buffer the caller keeps (nothing allocated
once it has grown): the layout is in `native/include/ffx_unity_texanim.h`.
`Runtime/TextureAnimations.cs` asks once per game update, and only in a room
whose import has animations; the game is read only while it is asked.

`RequestMapJump` is not supported: it always returns `false`. The upstream
title-load harness calls `Native_MapJump` only after a save has armed the
destination, from the title, with ctrl work 0 swapped in as the current
worker and its control bit forced on. Nothing checks that a jump is safe from
an arbitrary field, battle or cut-scene state, so a frame-boundary job alone
is not enough.

### PC menu

The native PC menu wrapper does not use Flash: `ParametersEnabled` reads the
last frame-boundary eligibility, `RequestParameters` queues a confirmed action,
and `ParametersResult` polls the ticket without allocating. A successful gil
request returns the authoritative gil plus one. N1 currently grants one update
to run a job, publishes the result in the next snapshot, and parks again. `CloseUnexpectedPcMenu` is a
recovery request, not a way to operate the original menu. `ShopState` (`ffxu_shop_state`,
`FfxGame.Shop.cs`, `native/include/ffx_unity_shop.h`) copies the active item or weapon/armour shop's
`"FXSH"` v1 snapshot into a caller-reused buffer (zero work while no shop is open). `ArenaCaptures`
(`ffxu_arena_captures`, `FfxGame.Arena.cs`, `native/include/ffx_unity_arena.h`, shared with lane B291
`capture-helper`) copies the save's 139-entry Monster Arena list (`0x00c86708`, monster/species/area IDs),
live capture counts (`MsGetMonsterCapture`), and unlock flags into a 1684-byte `"FXAC"` v1 buffer.
`ArenaState` (`ffxu_arena_state`, `FfxGame.Arena.cs`, `native/include/ffx_unity_arena.h`) copies the active
`sa_menu` / Monster Arena screen (`MainMask` bit 11, slot `0xb`, `mon_boku`) as `"FXAR"` v1 into a caller-reused
buffer (zero work while slot `0xb` is shut). `FormationState`
(`ffxu_formation_state`, `FfxGame.Formation.cs`, `native/include/ffx_unity_formation.h`) copies the
Triangle-menu Formation page's 192-byte `"FXFM"` v1 snapshot into a caller-reused buffer (lock-free,
zero work while Formation is closed). `EquipmentState` (`ffxu_equipment_state`, `FfxGame.Equipment.cs`,
`native/include/ffx_unity_equipment.h`) copies the Triangle-menu Equipment page's `"FXEQ"` v1 snapshot into a
caller-reused buffer (lock-free, zero work while Equipment is closed). Lane B449 adds the equipment table to the same
file and class: `SetEquipmentWatch` (`ffxu_equipment_watch`) switches a native watch on `g_Equipment` on or off (the
game's update does nothing while it is off), `EquipmentTableStamp` (`ffxu_equipment_stamp`) reads one 64-bit stamp a
frame, `EquipmentTable` (`ffxu_equipment_table`) copies the 4,400-byte table only after the stamp moved, and
`EquipmentRecord` (`ffxu_equipment_record`) reads one slot's 22 bytes for `ffxu.equip_marks.set`. `WeaponModel` (`ffxu_weapon_model`, `FfxGame.Content.cs`, `native/include/ffx_unity_classic.h`) maps a piece of gear's
`w_name` + owner record to its `chr/wep/wNNN` 3D model number (zero when none). `ItemIcon` (`ffxu_item_icon`,
`FfxGame.Content.cs`, `native/include/ffx_unity_classic.h`) maps an item id (`0x2000..0x2fff`) to its 2D menu icon
index on sheet `0x3dc0` from `item.bin` byte `+0x14` (`-1` when unavailable). Direct character and aeon
renaming (`RefreshCharRenameCatalog`, `CharRenameSeq`, `CharRenameCatalog`, `ApplyCharRename` in
`FfxGame.NameEntry.cs`, `native/include/ffx_unity_name_entry.h`) reads all 18 `g_SaveChrNames` slots
and active-language key tables and writes validated names on the game thread (including while paused).
List or count the exported `ffxu_*` symbols on the built library with `nm -D --defined-only unity/FFXUnity/Assets/FFXU/Plugins/Linux/x86_64/libffx_unity_core.so | awk '$3 ~ /^ffxu_/'` (pipe to `wc -l` for the total).

Before game start, `CheckInstallation` (`ffxu_game_check`) and `OpenClassicForSetup` run on a worker without a game handle; the check callback reports SHA-256 bytes on that worker. `ClassicRecentJson` (`ffxu_classic_recent`, `abi/import_recent.rs`) lists the latest classic imports and their state for the loading screen; any thread.

`SetApShare` (`ffxu_set_ap_share` / `ffxu_ap_share`, `FfxGame.ApShare.cs`, `native/include/ffx_unity_ap_share.h`) toggles optional full-party AP share (disabled by default) in the native core's `MsBtlGetTerm` hook (`native/ffx-unity-core/src/ap_share.rs`); safe before `Start` and live mid-battle.
`SetAlwaysSensor` (`ffxu_set_always_sensor` / `ffxu_always_sensor`, `FfxGame.Sensor.cs`, `native/include/ffx_unity_battle.h`) toggles optional always-on Sensor (disabled by default, display-only, nothing written to game memory) in `native/ffx-unity-core/src/sensor.rs`; safe before `Start` and live mid-battle.

`CursorSoundQuiet` and `CursorSoundStats` (`ffxu_cursor_sound_quiet`, `ffxu_cursor_sound_stats`,
`FfxGame.CursorSound.cs`, `native/include/ffx_unity_cursor_sound.h`, lane B476): the game's menu cursor
sound is counted in the native plug-in, and a walk FFXU makes of the game's cursor for the player keeps it
for its first tap only (`CursorWalk`): every extra tap is fed quiet and asks for a quiet window of three
game updates, which ends by itself.

`ReadGameMenu`, `SelectGameMenu` and `GameMenuSelection` (`ffxu_game_menu_state`, `ffxu_game_menu_select`,
`ffxu_game_menu_select_result`, `FfxGame.GameMenu.cs`, `native/include/ffx_unity_game_menu.h`, lane
menu-instant-select): the game's own menu that is up, and its cursor put on a row (and confirmed) in one of
the game's updates, with no key and no cursor sound. It knows two families. The menus an event script runs
itself, today the airship's: the `MENUS` table of `native/ffx-unity-core/src/menu_select.rs`, another script
menu is another row there. And the engine's own (lane menu-instant-select-lists): the Triangle menu, its
lists and tab bars, the shops' lists and a dialog's choice, `menu_select/engine.rs`, another list is another
row of its `WINDOWS`. Not battle's lists, yes/no questions, amounts and targets, which still walk. Use it
through `Runtime/GameMenuJump.cs`, or for a driver that walks a list, `Runtime/UI/ClickJump.cs`; either way
keep the key walk for a refusal.
