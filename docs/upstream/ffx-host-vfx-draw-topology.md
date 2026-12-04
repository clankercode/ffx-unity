# Capture primitive topology with each VFX draw

`ffx-host/src/vfx.rs::entry_draws` already reads a draw's render data via
`geometry + 0x24`. Capture its kind (`u32` at render data `+0xb8`) there,
before dispatching draw events, and retain it on `Draw` alongside the copied
indices. Export it in a versioned FXDR extension with legacy decoding for
old captures. Unity's local pre-capture scan can go away once this is pinned.

`InitVFXRenderDataLine` sets kind 1 (`ffx-glue-other/src/r3.rs`), and
`updateVFXRenderDataLine` writes two indices per line (`h4_k1.rs`). The
`opus_0582` line and point producers also distinguish kinds 1 and 0
(`ffx-vfx/src/slots.rs`). Consumers should render kind 1 as indexed lines
and keep it in separate batches from triangles. This observation does not
establish the correct handling of every other kind; audit those separately.
Kind alone does not find point lists: the `opus_0582` dot and break-spark
point instances write kind 0 explicitly (`slots.rs`, `hi_opus.rs`), and
ordinary triangle render data is not known to differ from them by kind
(the chr shadow blocks are kind 2, `h4_j5.rs`). Frontends still draw those
point lists as triangles; their capture needs whatever the draw uses to
pick its primitive, not only `+0xb8`.

At the original save 53 checkpoint, both frontends interpret the two rain
index lists as triangles, creating large gray sheets. A frozen Unity probe
using the same 3,000 endpoints as 1,500 lines removes the sheets without
removing the rain. This is not a blend or texture-name distinction.
