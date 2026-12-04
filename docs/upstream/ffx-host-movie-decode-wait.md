# A movie's game-side VP8 decode paces the game above 1×

Observed with ffx-rust `0bdfabe4`, embedded in FFXU on the real clock (test-box, 2026-12-04, lane B18). Reproducer: FFXU
developer save 22, movie 24 left to end on its own, at game speed ×2 (`--speed=2 --host-hitch-ms=20`).

**What limits a movie's speed.** Asked for ×2, a movie reaches about ×1.6 on test-box, while the field and battles reach
×2 (and about ×3.2 asked for ×4 or ×8). During a movie the game's speed jumps between about ×1.15 and the request every
second or two. In the slow phases the main thread waits about 20 ms an update (`main_wait_ms`) and the frame limiter
never sleeps.

**Where it waits.** The host's hitch sampler at 20 ms (`FFX_HOST_HITCH_MS=20`) took 200 slow updates of the ×2 movie
(mean 36 ms). 142 had a sample. In 93 of them the main thread was here:

    KERNEL32.dll!WaitForSingleObject <- Phyre_PEventFlagWin32_wait (0x004302a0)
      <- CDataFrameQueue_Front (0x00a3dd90)
      <- Phyre_PVideo_PVideoPlaybackWin32_updateTexture (0x00a284a0)
      <- PhyFMVPlayerManager_UpdateTexture (0x006d7680) <- graphicVideoUpdate (0x00645df0) <- Sg_MainLoop

Two more were copying a frame's planes (`PVideoPlaybackWin32_CopyPlane` `0x00a26fe0` under the same
`updateTexture`). The rest were spread over the game's own work (particles, shadows, job kicks).

**Why.** `updateTexture` (`crates/ffx-pcui/src/l9_video.rs`, `update_texture`) takes one decoded frame per update from
the frame queue `+0x40`. The reading thread fills that queue in `PVideoPlaybackWin32_DecodeLoop` (`decode_loop`), which
decodes each VP8 packet (`vpx_codec_decode`, ffx-movie's vendored decoder) and copies its three planes into a queue
slot. Above 1× the game asks for frames faster than that thread decodes them, so `Front` blocks the main thread until
the next frame is ready. The movie's frame (`g_FMVPlayerManager +0x6d8`) and with it the game's events advance only as
fast as the decoder.

**In FFXU this decode is not used.** Unity's own `VideoPlayer` decodes and shows the movie (`MovieView`). The game's
textures that `updateTexture` fills are never drawn. FFXU needs only what the game derives from the player: the frame
counter, the end, and the movie's sound stream (the Vorbis side, which is a separate queue, `+0x80`).

**Suggested upstream change (for the owner to choose):**

- A host option to run the movie player without decoding the picture. `decode_loop` would still take and pop each video
  packet, and still reserve and commit a frame slot (so the frame queue, the prebuffer count `+0x158`, the frame
  counter and the end behave as now), but it would skip `vpx_codec_decode` and the three plane copies. `update_texture`
  would skip `MapTexture` and `CopyPlane`. The movie's audio path is untouched. Frontends that draw the movie
  themselves (FFXU, gd-ffx) would turn it on; the default stays as now.
- Expected effect, not yet measured: a movie's speed set by the game's own work, as in the field (about ×2 at ×2), the
  ×1.15 phases gone, and less CPU at every speed.

FFXU works around the effect for lip-sync without this change: the movie's picture follows the heard sound
(`MovieView.SoundClock`), so it doesn't depend on the game's speed being steady.

**What FFXU does now (B18 slice 3, no host patch).** FFXU wraps the two decoder entries through ffx-host's port table
(`native/ffx-unity-core/src/media.rs`, `movie_decode` and `movie_get_frame`). For the full-screen movie's decoder only,
`vpx_codec_decode` reads the packet's show bit and returns at once; `vpx_codec_get_frame` hands back a zeroed I420
stand-in image of the movie's size for a shown packet. The decode loop, the frame queue, the frame counter, the end and
the movie's sound run as before. `--game-movie-decode` turns the game's decode back on for an A/B.

With the skip, a movie on test-box reaches ×2 to ×4 (was about ×1.45). Above ×2, Unity's picture keeps lip sync to the
movie's own sound, but the movie's sound runs a few percent behind the game's mix and the picture's cadence steps grow,
so a full-screen movie plays at most at ×2 for now (`MOVIE_SPEED_CAP`); the game's requested speed comes back at the
movie's end. The host option above would still be the cleaner fix, and would let FFXU drop both wrappers.
