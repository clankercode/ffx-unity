# Proposed ffx-host change: write a documents file through a rename

A save can be left empty. The owner's Classic autosave `ffx_000` was 0 bytes after a session of build 011
(written 04:41, the player quit at 04:49, 2026-12-04), and the slot was lost.

## Why it happens

The game writes a save in two steps, and the host carries out the first one at once:

1. `_wfopen(path, L"wb")`. `crt_stdio::open` maps `w` to `Files::open(name, true, 2)`, and disposition 2
   (`CREATE_ALWAYS`) opens the host file with `truncate(true)` (`crates/ffx-host/src/files.rs`). The save on disk
   is empty from this moment.
2. `fwrite(buf, 1, 0x6900, f)`, then `fclose(f)`.

Both of the game's writers do this: `SaveDataManager_debugSave_Internal` (`0x006f0510`, the autosave on map entry)
and `SaveDataMachine_WriteFile` (`0x006f0860`, the save menu). Anything that ends the run between 1 and 2 leaves a
0-byte file: a quit, a crash, a stop of the game thread, the front end closing.

There is also a path that needs no stop at all. `crt_stdio::open` truncates the file first and allocates the guest
`FILE` block afterwards (`e.alloc(0x20)`). `Heap::alloc` returns 0 when the host heap is full, so `_wfopen` then
returns 0 with the file already emptied. The autosave writer skips its `fwrite` when `_wfopen` gives 0, and the run
goes on with an empty autosave. Lane B17 measured the host heap filling after about 19 room loads in FFXU on the
pinned revision, so this may be how the owner's file was emptied. That link is read from the code, not reproduced
with the owner's session.

## What FFXU does without the change

`native/ffx-unity-core/src/abi/saves/guard.rs` chains both writers:

- Before the writer runs, the slot's file is copied to `ffx_NNN.bak` when it is a good save (0x6900 bytes and the
  game's CRC), through a temporary file and a rename. A slot that is new drops a backup left under its number.
- After the writer returns, a slot it left empty or short gets that copy back, and the front end shows a notice.
- A slot left empty by a stop is restored by the front end at start-up and whenever the save list is read
  (`SaveLibrary.Repair`). A slot with no backup is listed as damaged and can't be loaded.

Gates: `native/ffx-unity-core/tests/save_guard.rs` stops the game at `MSVCR110.dll!fwrite` inside the autosave
writer and finds `ffx_000` at 0 bytes with `ffx_000.bak` identical to the save from before.
`--selftest-save-guard=stop` and `=restart` do the same in the player and check the restore, the notices and the
damaged row.

This protects FFXU's two books. It doesn't protect other files the game writes the same way, and it costs one
extra 26,880-byte write per save.

## Proposed change

In `Files`, buffer a documents file opened for writing with disposition 2 (and 5), and publish it on close:

- `Files::open(name, true, 2)` resolves the target as today, but creates `<target>.<n>.tmp` beside it and records
  `(handle → temporary path, target path)`. The target isn't touched.
- `write`, `read`, `seek` and `size` work on the temporary file as they do now.
- `Files::close(h)` (reached from `fclose` and `CloseHandle`) flushes the file, calls `sync_all`, and renames it
  over the target. A rename is atomic on the file systems the host runs on, so a reader sees the old save or the
  new one, never a partial one.
- A handle still open when the run ends is dropped without the rename, and its temporary file is removed. The
  target then still holds the previous save.
- Disposition 1 (`CREATE_NEW`) and 4 (`OPEN_ALWAYS`) keep today's in-place behaviour: the game expects to read
  back what such a file already holds.

Two smaller points in `crt_stdio::open`:

- Allocate the `FILE` block before `Files::open`, and return 0 without opening when the heap is full. Today the
  file is truncated first, and the `FILE` write goes to address 0.
- The temporary names can't show up in the game's save list: `SaveDataMachine_ScanFiles` opens `ffx_000` to
  `ffx_199` by name and never lists the folder.

What it doesn't change: the bytes written, the order of the game's calls, and what the game reads back after its
own close.

## Test for the change

In a separate ffx-rust checkout:

1. Open a documents file that holds 10 bytes with disposition 2, write 5 bytes, and read the target from the host
   before the close: it still holds the 10 bytes.
2. Close the handle: the target holds the 5 bytes and no `.tmp` file is left.
3. Open it again with disposition 2 and drop `Files` without closing: the target still holds the 5 bytes and no
   `.tmp` file is left.

With the change in, FFXU's guard can stay as a second line (its backup is also what "Undo a save" would need), and
its stop gate changes its expectation from "0 bytes plus a backup" to "the previous save, untouched".

This is a local proposal for Max to review. Nothing has been opened upstream, and no change has been applied to the
submodule.
