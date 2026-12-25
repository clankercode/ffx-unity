land

# Review 1: mp-build298-guards

- Reviewed: `69d1485803b570df5e6bf5b2debbaa13e0429a24`, base `ffxu-dev` `351c14c44`
- Counts: 0 blockers, 0 majors, 4 minors (0B / 0M / 4m)
- None of the minors has to be fixed before landing.

## 1. UiWarmGlyphsTests.cs: OK

- `DrawsNothing` skips only the categories Control, Format, LineSeparator and ParagraphSeparator. Letters, punctuation,
  symbols, arrows and box-drawing are in other categories, so `§`, `♦`, accented letters and the like are still caught.
- The new test holds that for U+00A7 (as an escape) and U+2666 (as itself), each beside skipped characters.
- `RecordChar` also serves the C# UI scan. That scan was not one of build 298's two failures, so the skip hides nothing
  there that was reported before.
- `mods/multiplayer/` was scanned separately with a script, over raw characters, `\u{...}` escapes and decimal byte escapes:
  - The only printable non-ASCII character in a Lua string is U+2026 (`lib/chat_ui.lua:145`, `lib/place.lua:27`). It is in
    `PauseView.WarmGlyphs`.
  - U+203A also occurs, but only in comments (`lib/chat.lua:728`, `mod.toml:8`) and the README. It is warmed too.
  - `lib/chat.lua`'s `UNSEEN` table uses decimal bytes (`"\226\128\168"`), which the test's scan does not decode (true
    before this lane as well). Decoded by hand, all 51 characters are Cc, Cf, Zl or Zp.

## 2. ModdingToastFitTests.cs: OK

Texts compared with the Lua:

| Call | Result |
|---|---|
| `lib/extras.lua:479` | all 3 `step_out` reasons in `lib/possess.lua` are listed |
| `lib/extras.lua:668` | all 9 reasons reachable from the key are listed; "You walk as somebody already." is not reachable, since the key steps out first |
| `lib/extras.lua:673` | the fallback and two fiend names, as samples |
| `lib/marks.lua:269` | matches `KEYS` and `KEY_NAMES`, plus a player's own long key names |
| `main.lua:287` (`news`) | `elected` is true only with "You host the room now." (`lib/handover.lua:168-169`) |
| `main.lua:348` (`text`) | matches what `lib/battle.lua` says without `told`, but for m2 and m4 below |

- Unknown toasts still fail: another variable, the same variable in another file, `news .. why` and `news()` are each a
  problem, and the new test holds all four. A second call with a known variable or prefix changes the pinned count of 157.
- `CutAndListed` has 43 entries, and the run reports 157 texts, 43 cut, 43 listed. The test compares each cut row with its
  entry exactly, and the feed's font judges the width.

## 3. Checks (all run by this review)

| Check | Result |
|---|---|
| Files changed | the 2 test files only |
| `git status --short` | empty before and after |
| `python3 -I tools/check-privacy.py` | exit 0, "privacy: clean" |
| `git merge-tree --write-tree ffxu-dev HEAD` | exit 0 |
| `tools/unity.sh check` | exit 0, "FFXU compile ok" |
| `check-test-filter.py --base ffxu-dev "ModdingTests\|UiWarmGlyphsTests"` | exit 0, selects both classes |
| `tools/unity.sh test EditMode "ModdingTests\|UiWarmGlyphsTests"` | exit 0: 1085 total, 1084 passed, 0 failed, 0 inconclusive, 1 skipped |

- Skipped: `ModdingTests.Api41EveryFieldResolvesByItsBattleMapWhenTheGameIsThere`, which this lane does not touch.
- Results file: `.scratch/unity-EditMode.DrpUt26o.xml`.
- The lane's note on the filter is right: `ModdingToastFitTests` is a file name, and a filter with it misses
  `ModdingTests` (exit 1). Land with `ModdingTests|UiWarmGlyphsTests`.

## Minors

**m1. A seventh multiplayer toast is outside the guard.** `lib/follow.lua:251` calls
`self.ui.toast("Multiplayer: " .. self.jump_refusal .. ".")`, where `self.ui` is `ffxu.ui`. `ToastCall` matches only the
literal `ffxu.ui.toast(`, so the call is neither read nor reported as a problem, although the test's summary says "every
toast their Lua can raise". The regex is older than this lane, and the host still cuts the toast to the row at run time.
Follow-up: match `\bui\.toast\s*\(` and list the refusals (`ModHost.Api63.cs` `PlayerBusy` and `FieldWarp`, the native
warp's, and `NO_JUMPS`). Whether those texts fit the row was not measured.

**m2. A few of the mod's own reasons are missing from the `text` list.** The comment lets one FFXU reason stand for its
kind, but these are the mod's:
- `lib/seats.lua:40-52`, by way of `read_start`: "no seats", "seat N is no player", "seat N is empty", "seat N is nobody's".
- `lib/battle.lua:1681`: "its Overdrives are not shared any more: ...". By reading, it is toasted when FFXU lets go of the
  Overdrives while `apply_start` is still being retried (`b.applied` not set yet).

Both are rare, and the host cuts them at run time.

**m3. The comment on `DrawsNothing` says too much.** "No font has a glyph to warm" is not so: Lato-Regular maps U+00AD,
U+200B to U+200F and U+FEFF. The Format category also holds a few characters that can be drawn: U+00AD at a line break, and
the Arabic and Syriac signs U+0600 to U+0605, U+06DD, U+070F, U+0890, U+0891 and U+08E2. No shipped mod has any of these,
so nothing is missed today.

**m4. One listed text cannot occur.** "this game does not play by the rules 0x02": 0x02 is `ParityV2`, which is in
`SharedBattle.KnownRules`. A real one would be 0x04, 0x08, 0x10 or 0x20. It still serves as a sample of that text's shape.

## Not checked

- The full EditMode suite and the `Multiplayer*` classes were not run (no Lua or runtime file changed).
- That "whatever lives here." is wider than every fiend's name was not measured.
