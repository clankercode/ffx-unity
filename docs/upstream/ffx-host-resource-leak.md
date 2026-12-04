# Proposed ffx-host change: give released resources' copies back, and reuse freed heap blocks

`ffx-host-resource-leak.patch` applies to the pinned ffx-rust revision
(`0bdfabe`). Found by lane B17 (character-pose), 2026-12-04. No change has been
applied to the submodule.

**Decision (the owner, 2026-12-04): FFXU carries this patch** until ffx-rust has
an equivalent fix. `upstream/` stays read-only: FFXU's native build applies the
patch to its own copy. How it's carried is in `docs/lanes/BACKLOG.md` ("Carry the
host heap fix").

## What goes wrong

The host's heap only grows, and a long session fills it. Past that point the
game's allocations fail, loads come up incomplete, and a few loads later the
game thread ends.

Read in `crates/ffx-host/src`:

1. `gfx.rs` keeps a CPU copy of a device resource on the host's heap. It is
   allocated in three places: `create_buffer` (every buffer, when it is made),
   the texture creates (when the CPU can map the texture) and `map` (when there
   is no copy yet).
2. `IUnknown::Release` reaching 0 tells the back end and sends `Msg::Release`,
   but the entry stays in `resources` and its copy is never given back.
3. `imports.rs`: the heap is one fixed region (`HEAP_SIZE`, 512 MB). `alloc`
   reuses a freed block only for a request of exactly the same rounded size,
   and otherwise takes new space from the end. Blocks are never split or
   joined. At the end it answers 0.

When `alloc` answers 0, `Map` returns `E_OUTOFMEMORY` and the game's own
`malloc` and `HeapAlloc` fail too: they end on the same heap.

The address space is not what runs out. `VirtualFree` and `FreeLibrary` never
return a range either, but it stayed at 1,330 MB mapped with a 2,560 MB gap in
every run.

## Measured

FFXU's pose check (`--selftest-pose --pose-then=...`, docs/dev-tools.md) loads
developer saves one after another in one process and logs
`ffxu_host_memory` after each. All runs on test-box-2, headless.

**The same four rooms in turn** (saves 82, 56, 8, 12):

| Load | Room | Heap high-water mark | Added by this load |
| --- | --- | --- | --- |
| 1 | nagi00 | 119.4 MB | |
| 2 | maca01 | 146.9 MB | 27.5 MB |
| 3 | bsvr02 | 163.0 MB | 16.1 MB |
| 4 | slik04 | 168.6 MB | 5.6 MB |
| 5 | nagi00 | 208.4 MB | 39.8 MB |
| 9 | nagi00 | 295.8 MB | 38.9 MB |
| 13 | nagi00 | 383.2 MB | 38.9 MB |
| 17 | nagi00 | 469.6 MB | 38.9 MB |
| 19 | bsvr02 | 512.0 MB | full |

Every reload of a room adds the same amount again (nagi00 38.9 MB, maca01
27.3 MB, bsvr02 15.7 MB, slik04 5.6 MB): 22 MB a load on average, nothing
given back.

**23 different rooms** (one save each): 73 MB after the first, 402 MB after
the twenty-third. 15 MB a room on average, between 2.5 and 40 MB.

Growth does not follow the number of character loads (25 loads with 39 MB, 18
loads with 16 MB), so there is no figure per character.

**At the end** (the four-room run):

- the log's warning at 85% came during load 17, the heap was full during
  load 19;
- the next two rooms came up with 4 of their 5 and 7 of their 11 character
  models, and 16 sound projects failed to create (`Fail to create SFX
  project`; one in a normal run);
- three loads after full, the game thread ended: `unported address
  0x00000000 ... called from IggyMenuManager_dispatchMouse`.

**The owner's session** (2026-12-04, one boot): 28 room loads and 450
character loads before the scene that broke. At 15 MB a room from 73 MB that
is about 490 MB of the 512. In that scene every cloth piece of the characters
loaded for it had 0 vertices (Yuna's braid and sleeves, the belts, her staff),
a spell's library failed to load 11,721 times (`MagicFile: Load() failed.
hinst=0`), so the aeon she summoned never came, and the game printed 63
"Failed to find data block/vertex stream to satisfy RDT Color" lines. None of
those lines appears earlier in that session, in FFXU's sweeps or in the 110
reference logs.

That link is by timing only. Neither run above produced a cloth piece without
vertices or a failed spell library: in the four-room run the characters that
loaded after the heap was full had all their cloth, and the 23-room run
reached its time limit at 85%. A path exists in the code
(`graphicCharacterInstanceGetClothVertexBuffers`,
`crates/ffx-prender/src/h3_glue67.rs`): a piece whose vertex buffer cannot be
made is not mapped, and its vertex count comes from the map's outputs, which
are cleared once for the whole set-up. That gives 0 for a set-up's first
piece and the size of the piece before it for a later one. What a failed map
itself leaves there was not checked, and none of this was seen to happen.

## What FFXU can do without the change

Nothing that stops it:

- `Gfx::resources` and `Resource::copy` are private, and no public call frees a
  copy: a hook on the game's release path has nothing to call.
- `HEAP_SIZE` is a constant, not an option of `ffx_host::Options` or
  `gfx::Config`.
- FFXU runs the host's null back end, which never sees the copies.

FFXU makes it visible instead (docs/dev-tools.md, "Host memory"): a log warning
when the heap passes 85% and when it is full, the same line on the F12 panel,
and a note for every cloth set-up the game builds with a piece without
vertices, with the vertex buffer's create and map answers
(`native/ffx-unity-core/src/cloth_note.rs`).

## The patch

Two parts, 239 lines with their tests:

1. `gfx.rs`: when a resource's last reference goes (its own `Release`, or its
   last view's), its copy goes back to the heap and `seen` is dropped
   (`Gfx::free_copy`). The entry stays, as the COM object does; a `Map` of it
   would make a new copy. A copy is zeroed when it is made (`alloc_copy`): it
   used to be new heap space, which nothing had written, and is now often a
   block another copy gave back.
2. `imports.rs`: the heap gives the smallest freed block that holds a request,
   keeps what is left of it as a freed block, joins a freed block with its
   freed neighbours, and takes a freed block at its end back as new space.
   `Heap::release` takes the memory mutably for that (`exec.rs`: its one
   caller), and frees only a block the heap gave and still holds: a freed
   block now serves any smaller request, so a block freed twice, a pointer
   into a block or a block whose size word was written over must not put
   memory in use among the freed blocks. `Heap::used` is new: where the
   heap's last block ends. The test reads it, and a front end can.

Part 1 alone would help only where the next room asks for the same sizes; part
2 alone has nothing to reuse, since the copies are never freed.

Tests, in a separate ffx-rust checkout with the patch applied:

```sh
FFX_GAME_DIR=<the game folder> cargo test -p ffx-host --lib --no-default-features
cargo clippy -p ffx-host --lib --no-default-features -- -D warnings
cargo fmt -p ffx-host -- --check
```

Run there on 2026-12-04: the unpatched tree, 155 passed and 0 failed; with the
patch, 157 passed and 0 failed (the same 155 and the patch's two new tests).
Clippy and the format check are clean with the patch.

- `imports::tests::freed_blocks_serve_requests_of_other_sizes`: splitting,
  joining in either order, frees that must change nothing (a block freed
  twice, one freed after it joined its neighbour, a pointer into a block in
  use, no block at all), the heap's end coming back, and the blocks still
  lying one after another from the heap's start.
- `gfx::tests::a_released_buffers_copy_goes_back_to_the_heap` (needs
  `FFX_GAME_DIR`): 16 buffers of 256 KB made, mapped, written and released;
  each new copy reads as zeros, and the heap's end moves only by the buffer's
  own object each time (it moved by 4 MB in all before).

Not tested: the `dev-unicorn` and `gfx-wgpu` builds, and ffx-rust's own gates
(its oracle and gate-capture comparisons).

## What the patch changes besides memory

Found in review (2026-12-04); ffx-host's own tests would not catch these.

- **Addresses.** Every heap address after the first free differs from an
  unpatched run's. Anything that compares or records addresses changes.
- **Old bytes.** `malloc` and `HeapAlloc` without the zero flag now often
  return a block that held something else. Before, most blocks were new
  space, which reads as zeros. Code that relied on that without asking for
  zeroed memory behaves differently. The layer's own copies are zeroed by the
  patch; the game's own allocations are not. One run with them zeroed too
  showed nothing different ("The game with the patch", below).
- **A buffer released while it is still bound.** Its copy is freed at once.
  A real device keeps a bound resource alive. Three readers then see zeros in
  place of its last contents: a draw's constant-buffer window (`window`), the
  dynamic buffers' snapshot (`rings`) and a capture's `buffer_now`. All three
  run only with the recording on or a gate capture armed. FFXU boots with
  `no_record` and never arms a gate capture, and its effect and cloth frames
  (`vfx.rs`, `cloth.rs`) read the game's own arrays, not these copies. For
  ffx-rust's recordings and gates the copy would have to stay until the
  buffer is unbound.

## The game with the patch

FFXU's native library built against a patched copy of ffx-rust (in a scratch
folder; nothing of it is committed), and the two runs above repeated on
test-box-2 with the same commands. The patch was run in two states: a first one
without the stricter free, the heap's end coming back and the zeroed copies,
and the final one in the `.patch` file.

| | Without the patch | First state | Final patch |
| --- | --- | --- | --- |
| Four rooms in turn: loads done | full during load 19, the game thread ended after load 21 | all 37 | 35 (time limit) |
| Four rooms in turn: heap after load 1, at the last load | 119.4 MB, 512.0 MB | 117.7 MB, 124.7 MB | 117.8 MB, 117.8 MB (124.5 MB at most) |
| 23 different rooms: heap after room 1, room 23 | 73.2 MB, 402.0 MB | 73.7 MB, 118.5 MB | 72.7 MB, 110.5 MB (129.5 MB at most, room 26) |
| 23 different rooms: added per room | 15 MB | 2.0 MB | 1.7 MB |

In every patched run no cloth set-up had a piece without vertices (298, 285
and 159 set-ups built), no memory warning was logged, and one sound project
failed to create, as in a normal run. Both different-rooms runs loaded the
same rooms in the same order as the unpatched run, with the same number of
character models in each.

Without the patch and in the first state the figure is the heap's high-water
mark. With the final patch the heap's end comes back, so the figure falls as
well as rises.

**One villager: hidden without the patch too.** In Besaid village
(`bsvr02`) the villager `n028` is sometimes hidden when the room's report is
made: 6 models then, not 7. It is the game that hides him, not FFXU: his hide
flag has bit 8 (the distance cull) and his model is loaded. Hidden, he stands
near (-4.7, 0, -5), out of the fixed camera's view; shown, he is 35 to 70
units further along the room, and one run caught him walking between the two.
Over the day's 10 runs that load the village (39 loads):

| | First village load of a process | Later loads |
| --- | --- | --- |
| Without the patch (5 runs) | hidden in 3 of 5 | 0 of 8 |
| First state (1 run) | 0 of 1 | 0 of 8 |
| Final patch (4 runs, one of them zeroing every block the heap gives) | 4 of 4 | 6 of 13 |

He is hidden in a first load about as often without the patch. The six later
loads are all from one final-patch run; the three final-patch runs after it
showed him in all 6 of theirs. That one run is not explained. The other three
rooms had the same models in every load of every run.

**Classic effects, with and without the final patch** (test-box, the sweep's
map-and-effects pictures of developer saves 7, 12, 22, 48, 53, 56 and 80, two
runs of each player, every run held at the reference's update). The patched
pictures differ from the unpatched ones by no more than two runs of the same
player differ from each other:

| Save | Unpatched, run 1 against 2 | Patched, run 1 against 2 | Unpatched against patched |
| --- | --- | --- | --- |
| 7 | 0.62 | 0.87 | 0.51 to 0.54 |
| 48 | 0.77 | 0.06 | 0.50 to 1.00 |
| 56 | 0.10 | 0.10 | 0.09 to 0.15 |
| 80 | 0.05 | 0.22 | 0.22 to 0.29 |
| 12 | 11.95 | 2.98 | 1.07 to 12.62 |
| 53 | 14.71 | 10.92 | 11.24 to 14.22 |
| 22 | 70.29 | 73.64 | 0.66 to 107.56 |

(Mean RGB difference, 0 to 255.) Saves 12, 22 and 53 vary between runs of one
player: save 12's camera sits 3 pixels higher or lower on the swaying ship,
save 53 is rain, and save 22 shows one of three moments of its scene (a deck,
the sky, or black: black in 2 of 6 unpatched runs and 1 of 6 patched). This
covers the worry about a buffer released while bound for FFXU's pictures, as
far as seven saves can.

**FFXU's memory reading.** `ffxu_host_memory` walked the heap's blocks from
its start, which finds the high-water mark only while blocks are never
changed once made. With the final patch that walk read 61.7 MB of a heap at
107 to 129 MB, so the warnings would never have come. FFXU's build script now
looks for `Heap::used` in the host's source: with it the reading is the
heap's own figure, without it the walk, and `heap_from` in the JSON says
which (`native/ffx-unity-core/build.rs`, `src/abi/diagnostics.rs`; one test
covers both). With the patched host it read 98 to 121 MB over 26 reports,
`heap_from` "host".
