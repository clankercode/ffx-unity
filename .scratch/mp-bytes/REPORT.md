ready 4e197b26e

# mp-bytes (B596): mod API 57

## Exposed (`api = 57`; absent below it)

- `ffxu.bytes.writer()`: `u8 u16 u32 i8 i16 i32 u64 f32 f64 bytes utf8 str16`, chainable, little-endian; `len()`, `str()`; at
  most 1 MiB. A number that doesn't fit is an error. `u64` takes decimal text, or a Lua number up to 2^53.
- `ffxu.bytes.reader(s)`: the same reads, plus `skip left pos ok`. A short read or bad UTF-8 fails the reader for good
  (0, "0" or ""); nothing raises for what the data holds. `u64` gives decimal text.
- `ffxu.bytes.to_utf8`, `from_utf8`, `deflate`, `inflate(s, max)`, `fnv1a(s[, seed])`, `mul32`, `hex`, `unhex`.
- `ffxu.json.encode`, `decode`, `list`: strict JSON, 64 KiB, 8 deep, `nil, why` on refusal.
- `ffxu.clock.ms()`: monotonic, whole milliseconds.
- For every mod, whatever its API: `string.byte` gives 255 for byte 255 (vendored MoonSharp, was 63).

Documented in `docs/modding.md`, API version 57; its example is run by a test.

## Tests

- EditMode, lane filter `ModBytes|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`
  on 4e197b26e: exit 0, 566 of 567 passed, 1 skipped, 0 failed. `ModBytesTests` 54 of 54.
- Wider filter over the other users of the mod host and its read-only views: exit 0, 1053 of 1055, 2 skipped. Run at
  review 1's fixes, not again since (only inflate and the charge of `json.encode` changed after it).
- `tools/unity.sh check` exit 0 (same C# as 4e197b26e); `tools/check-test-filter.py` exit 0.

## Review 2 (1 major, 2 minors): all addressed, see fix-2.txt

- `inflate` builds a block's tables about 40% faster and allows one block with codes of its own for every 256 bytes
  written (64 free), not 64. The review's 36 KB stream is refused after 0.9 ms (was 4.8 ms, handler stopped 100 of 100).
- A refused `ffxu.json.encode` is charged for the text it wrote; the docs name `motion_frame` as left out.

## Review 1 (1 major, 7 minors): all addressed, see fix-1.txt

- `inflate` refuses streams of hollow blocks (`too many blocks for its data`) and builds the fixed codes once.
- Still true: `max` = 1 MiB doesn't fit a handler (9 ms for ordinary data, up to 45 ms for a hostile stream). Up to 64 KiB
  does: about 1.5 ms at worst, but 3 ms when the stream is longer than 64 KiB itself, which on a busy box still stopped
  2 to 14 of 100 handlers; the docs say to refuse such a stream by its length first. 64 KiB of tiny JSON values doesn't
  fit either. Both are in the docs.
- ffxu-dev merged (c9c53b5bb), no conflicts.

## For the reviewer

- Compressing uses DeflateStream; expanding uses our own inflater (`ModInflate.cs`), since DeflateStream can't tell a
  cut stream or data after the stream. This is the part most worth a second look.
- An unmarked empty table encodes as `{}`; `ffxu.json.list()` makes it `[]`.
- `string.format("%c", 0)` gives an empty string (MoonSharp, as Lua 5.1). Not changed, noted in the docs.
- The only bundled `string.byte` (smart-autobattle, UTF-8 continuation bytes) treats 63 and 255 alike.
- `CurrentApi` is 57: on a merge keep the larger. 56 is mp-net's.

## Not done or not verified

- All seven items are done.
- Not run in an IL2CPP player: DeflateStream, the inflater, the writer's and reader's userdata descriptor.
- No live player run, and no message exchanged with a real relay or the desktop mod.
