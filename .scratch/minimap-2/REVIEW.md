review minimap-2: land with follow-ups
181bb15a

## Findings and fixes

- **Name entry double-handled Ctrl+Enter (fixed 243f142a).** Insert / Ctrl+Enter now open the bug report over
  capturing views. Name entry in pad mode (no text field focused) still read the keyboard and pad behind the box:
  Ctrl+Enter both filed the report and submitted the name. Fix: `if (BugReports.Active) return;` in
  `Runtime/UI/NameEntryView.cs:245`. Test `BugReportTests.EveryCapturingViewThatReadsTheKeyboardYieldsToTheBugReport`
  (`Tests/EditMode/BugReportTests.cs:195`) scans Runtime for views that capture and read `Keyboard.current`; all 8
  must guard `BugReports.Active`. It failed on name entry before the fix.
- Native export `ffxu_map_destinations` (`abi/map.rs`): every read is bounds-checked through `read<T>`, catch_unwind
  is in place, the count is capped at 256, and it returns 0 outside a running room. The layout is 36 B in Rust, the
  header and C#. It matches upstream `AtelGetGuideMapActorInfo`, including the map 0x99 story-0x618 override.
- Direction on the rim matches the room map (mihn00 crop); the arrow array is pre-allocated, so 0 B per frame.
- Merged ffxu-dev 556761c3 cleanly (181bb15a). The new CharacterRenameView doesn't capture the keyboard.

## Checks (on 181bb15a)

- Native: clippy clean; core tests 412/0/2, rest PASS; build and install-unity OK, 231 `ffxu_` exports including
  `ffxu_map_destinations`.
- `unity.sh check`: compile ok. EditMode `Map|Minimap|BugReport|PauseInfo|FfxuKeys|Hotkey|NameEntry`: 215 total,
  212 passed, 0 failed, 3 skipped.
- x-boss `--selftest-bug-report-overlays --devsave=7`: PASS, 5 reports (minimap, enlarged map with Esc cancel,
  room graph, Esc menu, game menu); 0 exceptions.
- x-left sweep 7 15 27: 3/3 PASS, exact; median / worst 6.897 / 9.321.

## Follow-ups

- `Modding/ModWindows.cs:455` forwards every key (Insert, Ctrl+Enter, typed text) to a hovered mod window while the
  box is open.
- `UI/SphereGridView.cs:604`: the numpad +/- and Square pre-poll shortcuts aren't gated on `BugReports.Active`.
- `MapMarkers.DestinationDirection` approximates the game's history-dependent AngleStep smoothing.
- The legend's 9-10 items plus hints may crowd the 44 px foot bar at narrow widths.
