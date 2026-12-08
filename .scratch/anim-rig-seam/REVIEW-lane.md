land with follow-ups

Reviewed ffxu-dev..3ae0c028. Classic and Remastered without identity compute the same numbers. Per frame they add
only three field stores per actor, one list clear and one dictionary lookup: no allocation, no LINQ. The blink lids match the old table on all 7 models: I checked c101-c108 in `rigs/chr`, and Lulu
uses `Eyelid.R`=232 and Auron `Eyelid.L`=69. The defects are all on the mapped (identity) path.

## Findings (by severity)

1. **Medium: the grip counts the socket offset twice.** `StateView3D.cs:1838-1845` (`PlaceOnSockets`) measures the grip
   against the game *element* (`GameBonePose(h, …, w.ParentBone)`). It then applies the grip to the shown *socket*
   frame, which `RigMappedView.SocketFrame` builds as element + `NodeOffset(offset)`. Every socket with a non-zero
   offset moves its prop by that offset, even under identity. The logs show this: w066 on `Item.L` moved 0.018 and
   w071 0.025, where identity should give 0.000. The via path returns an element frame, so the branches disagree. Fix: take the grip against the
   game socket frame (game element pose × the game map's offset for that socket), or have `ElementFrame` return the
   shown element frame on both paths.
2. **Medium: "via" picks the nearest element by distance, every frame.** `IRigView.cs:155-176`. Spec §4.5 and gd-ffx
   `AttachMap` say "the nearest mapped bone *above* it". Distance can pick another limb. It is redone every frame, so the carrier can flip and the prop jumps. Under identity
   `rel` is exact whatever is picked, so the identity check cannot catch this.
   Fix: walk the parent chain to the first posed named ancestor, and cache it per (model, element).
3. **Low-medium: `SocketFrame` and `Node()` skip the posed check that `ElementFrame` now has.**
   `IRigView.cs:134` and `GroundShadowView.cs` `Named()`. 3ae0c028 fixed unposed attach nodes for props only, not for
   every reader. `CameraModes.MappedEye` (`Head`) and shadow feet would read a node left at rest if a model's socket
   sits on a non-skin element. Latent today. Fix (RULES:
   fix the class): put `Posed` inside `SocketFrame`/`Node`, then fall back to the bone of the same name.
4. **Low: a live F7 switch from Classic to Remastered with identity on does nothing.** `StateView3D.cs:680` builds
   `MappedView` only in `Attach`, so attached and pooled nodes stay classic until they reattach. Meanwhile
   `mappedSeam` is true, so props are queued and then skipped. Remastered→Classic is fine. Fix: build the view lazily on first `View` while
   `WantsMappedView()`, with a tried flag.
5. **Low: pooled nodes keep their last snapshot.** `n.Frame`/`FramePrevious` hold the whole `Actor` and its bone
   matrices, and `Pool()` (`StateView3D.cs:2018`) does not clear them. `SocketFrame(slot, element)` (no callers yet)
   returns stale frames for hidden slots. Fix: clear both in `Pool`, and when a node is skipped as inactive.
6. **Low: the startup check parses all 856 maps.** `rig.rs` `rig_cache_status` → `is_current_rig_file` parses every
   `.rig.json` (about 8.4 MB) into a `Value` on every start, though it runs off the main thread. The "missing" count
   also includes models the catalog can never map, so they warn on every start. Fix: read only the `format` field,
   and leave out models the catalog skips.
7. **Low: the tests do not pin the moved readers.** In `RigMapTests.ClassicSeamReturnsTodaysNumbersBitEqual`, the
   `GameElementPose` and `Skeleton` asserts compare a method with the one it calls, so they pass by construction. Only
   `SkinnedElements` checks a hard-coded expectation, and nothing covers a retargeted (swapped) `BoneDriver`. No
   player run tried the classic-path ragdoll grip: `rag-classic` FAILs because ragdolls are off in Classic
   (`RagdollDirector.cs:238`). Fix: add a swapped-`BoneDriver` case to `SkinnedElements`. Run
   `--selftest-ragdolls --battle=8,0,4` in Remastered *without* identity. Add a test with a non-zero offset socket for
   finding 1.
8. **Note: re-run the bench.** luca-rem main-work p99 went from 4.80 to 5.41 ms, which nothing here explains.

IL2CPP/C# 9 and null handling: OK.
