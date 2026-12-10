ready 22689966

# B212 (`esc-movie`) Report

**Cause.** Every archived failing `--media-menu-pause` log has `ffx: focus lost at frame N (Application.isFocused False)`
before the Esc and no gain after (`evidence/before-*.log`). Two faults chained:
1. Product: `GameHost.Update` read FFXU's own keys (`PauseView.ReadOpenInput`, gated on `Focused`) before B42's regain by
   "a key was pressed in the window". The first Esc after a focus flap opened nothing; movies, cutscenes, battle and the
   skip share that reader.
2. Self-test: `MediaSelfTest` added its keyboard after the loss; the Input System's default background behaviour disabled
   it, so the Esc never arrived.
The brief's other leads were ruled out from the code.

**Fixes.**
- `Runtime/GameHost.cs:46`: `Focused` settles on the frame's first read (`SettleFocus` :445, first in `Update` :319;
  `_settingFocus` :470). `Runtime/UI/PauseView.cs:387` unchanged.
- `Runtime/SelfTests/SelfTestInput.cs:111`: `DevicesIgnoreFocus` (`IgnoreFocus` for any `--selftest*` run);
  `MediaSelfTest.cs:74` presses through `SelfTestInput`.
- `--focus-drop` (`SelfTestInput.cs:222`): the flap on demand, before each key.
- `tools/repeat-run.sh` (+ unit test, docs): N runs, verdicts from the logs, each line names its player; `--player SHA`
  stops on another player.
- `Tests/EditMode/PauseFocusTests.cs`: 13 tests.

**Runs on x-left**, windowed with `--audio` (`.scratch/esc-movie/evidence/`)

| | player | runs | result |
|---|---|---|---|
| natural, before | release 119 `9223792d` | 10 | 10 pass, no flap: not on demand today |
| `--focus-drop`, hook only | `b97c900f` | 2 + 2 + 2 | 6 fail (menu-pause: "the Esc menu did not open (route OpenMenu)") |
| `--focus-drop`, fixed | `92c06e13` | 3 + 3 + 3 | 9 pass, each `focus lost 2 gained 3` |
| natural, fixed | `92c06e13` | 20 | 20 pass, 0 fail; one real flap (frame 4; the Esc regained it and opened the menu) |

**Checks.** On `92c06e13`, and again on `9d9c3268` (ffxu-dev `2fc985de` merged; the tip differs only by later BACKLOG
entries): `tools/unity.sh check` compile ok, EditMode `Pause|GameInput|Media|CutsceneSkip|FfxuKeys` all pass (109 of 109,
then 116 of 116), sweep 7 15 27 exact 3 of 3. On `9d9c3268`: `--focus-drop` 1 of 1, natural 3 of 3.
`tools/tests/test_repeat_run.sh`: PASS. Cost: not measured.

**C#, not Lua:** the frame order inside `GameHost.Update` is input plumbing.

**Owner check.** Switch to another window and back, then press Esc once during a movie or cutscene: the PC menu opens on
the first press.

**Notes.** A headless run is muted: `--media-menu-pause` needs `--windowed --audio`. `--selftest-cloister-manual
--devsave=7` fails before any key on three players (hidden focusable controls): not this lane's.
