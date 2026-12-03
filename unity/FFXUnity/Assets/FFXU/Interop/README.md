# FFXU.Interop

`FfxGame` is the managed face of the ABI. Refer to `native/include/ffx_unity.h`
and its area headers for argument and wire-format definitions. `GameHost`
owns the instance; other Unity code calls `GameHost.Instance?.Game` from the
main thread. The constructor checks ABI v2 and reads the library version. The
platform can boot only once per process. `Stop` consumes the handle even on timeout. It waits at most two seconds;
`false` means a native thread may remain until process exit. In the Unity editor,
leaving Play mode or reloading assemblies releases input and disconnects
audio but retains the native game. The next Play resumes the live game and
keeps its original game and documents directories; restart the editor for a
fresh boot or to change directories. Editor shutdown stops the game.

`SetPaused` parks at a published native frame boundary; `IsPaused` acknowledges
that the park has been reached. `Step(n)` permits exactly `n` updates, then the
game parks again. Real time and native workers keep running during the park;
the frontend owns menu audio ducking. A queued debugger menu job can permit one
update without releasing the pause.

`SetFast` uncaps native updates and mutes audio without stopping snapshot publication.
Use it behind a skipping screen: Unity decides whether to present the snapshots.

`PadState` must advance its packet number whenever an input changes.
`GetPadVibration` reads the low- and high-frequency XInput motor speeds as
unsigned 16-bit values (zero for a disconnected slot).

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
(library not open, invalid name, not in the archive). `RequestMovieSkip`
takes the movie's player and open (`MovieEvent.seq`): from the call the
movie's sound is silenced and its queued mix dropped, and the game thread
runs the game's own armed-skip writes once the movie has shown frame 2 (the
seek is a stub in ffx-rust: the scripts see the end and tear the player
down). `MovieState` reports the skip's progress (`skip_pending`,
`skip_rejected`, updates after the press). `SetAudioVolume` sets the
player's own levels. None of these operate on the Flash opening.

`TextureRequest` queues decode work on a two-worker pool. When the queue is
full it returns `false` immediately and does not produce a finished result.

`RequestMapJump` is not supported. The upstream title-load harness invokes
map jump only after a save has armed the destination and the title script
holds Atel control. That does not establish a safe transition from arbitrary
field, battle, or cutscene states.

Before game start, `CheckInstallation` (`ffxu_game_check`) and `OpenClassicForSetup` run on a worker without a game handle; the check callback reports SHA-256 bytes on that worker.
