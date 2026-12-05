review hotkey-capture: land with follow-ups
eb43a83f

# Review of lane B74 `hotkey-capture` (Opus high)

Reviewed `lane/hotkey-capture` from 4c7e20ae (implementer's head) to eb43a83f (head with the review's commits).
`ffxu-dev` had not moved (`git log HEAD..ffxu-dev` empty), so nothing was merged.

## Findings

1. **Fixed (890b046e): game keys blocked after every capture release.** `GameHost.Capture(who, false)` called
   `GameInput.BlockHeldInput()` for every captor, the loading screen and name entry included. A direction or stick held
   through a slow room change stopped walking until let go. Hotkeys aren't involved there, so this was out of the
   brief's scope. The release now calls only `FfxuKeys.BlockHeld()` (hotkeys). The views that want the game's held keys
   blocked (launcher, room graph, Atel view, operations menu, test helper) already call `GameInput.BlockHeldInput()`
   themselves.
   - Proved live with a new probe, `--selftest-hotkey-capture --hotkey-walk-through`: hold Up, a stand-in captor takes
     the input and lets go, and the leader must walk at least 2 units in the next second.
   - Before the fix (old line restored in a temporary build, not committed): **FAIL, 0.0 units**.
   - At eb43a83f: **PASS, 45.8 units in 1 s**.
2. **Real typed text: not provable in a headless player.** I added the `--hotkey-real-text` probe (739d340a). With
   the room graph search focused, it types `m-` through `InputSystem.QueueStateEvent` + `QueueTextEvent` on the
   `Keyboard` only.
   - Result: the search stays **empty** (`''`); the room map stayed shut and the FPS wish didn't flip.
   - Cause: FFXU has no `EventSystem` / `InputSystemUIInputModule`. In the player, UI Toolkit takes key-down and text
     from the OS event queue (IMGUI events via InputForUI), not from InputSystem device events.
   - So the implementer's hand-sent `KeyDownEvent` is the only way a self-test can put text in the field. It proves the
     gate, not that a real keyboard's `m` is kept from the hotkeys.
   - The gate itself doesn't depend on the input path: it checks the panel's focused element, which a real click or `/`
     sets. A live typed `m` still reaches `Keyboard.current.mKey` the same way, so the gate should hold.
   - **Owner check:** in a build, open the room graph (`~`, Room graph), press `/`, type `m-` and press F9. The search
     shows `m-`, the room map stays shut, the FPS display and frame times don't change. Then Esc, Esc, and `M` opens
     the room map. Repeat in the Atel view's search and in name entry.
3. **Name entry (mask `0x4000`): proven only in code and EditMode.** `FfxuKeys.HotkeysFree(host)` treats the mask as
   captured, and `NameEntryView` captures as well. No live run typed a hotkey letter into name entry. Part of the owner
   check above.
4. **EditMode flake, not this lane.** On 739d340a, `ModdingTests.NativeCapsStopHugeAllocationsAndPatternDos` took
   128.8 ms against its 100 ms wall-clock budget (1271/1/7). It is the flake already in BACKLOG. eb43a83f passed
   1272/0/7.

No other bugs found. No key can stay blocked forever:
- `TickBlocked` clears a blocked key or pad button once it reads released.
- The InputSystem's default background behaviour resets devices when the window loses focus, so a key held across a
  focus loss reads released.
- `IsKeyBlocked`/`IsPadBlocked` also clear on a fresh press in a later frame.

## Keys checked

- **Live PASS on x-boss:**
  - `~` opens the launcher.
  - Room graph search holds `m-`; `m`, `-`, R3, F7, F8 and F9 stay quiet while it is focused.
  - First Esc leaves the search, the second closes the graph.
  - A held `M` stays quiet after the release; a fresh `M` opens the room map; Esc closes it.
  - F10 opens Settings; F7 stays quiet while Controls waits for a key bind; F7 switches the look after Settings closes.
- **Other self-tests, all PASS:** controls (K toggles the FPS display, `-` does nothing); ops-cameras quick (`\`
  operations menu, Free, Third and First person, Tab); live-look awkward (F7 on Settings › Graphics); graph-keys and
  graph-pad.
- **By reading the code:**
  - Esc still opens the PC menu in play: the route is unchanged when nothing captures and no text field is focused.
  - Esc in a focused text field reaches only the view's own handler, and the blur blocks the held Esc until it is
    released, so the next Esc opens the menu.
  - Free camera WASD/E/Q, Tab, L3: `HasInput` → `HotkeysFree`.
  - `\` tap counting is unchanged when free.
  - Speed keys and chord: guarded, the name-entry mask kept.
  - F6 quick save: `PressedFree`, same conditions as before plus text focus.
  - F12: now needs focus.
- **Not run live:** the battle camera keys (`.`, L3), End (skip movie), F6 and F8 in plain play.

## Text-focus panels

`FfxuKeys.WatchTextFocus` covers three documents: `Ui`, `StateOverlay` and `SetupFlow`. Every text input in FFXU sits
in one of them:

| Text input | Document | Covered |
|---|---|---|
| Room graph search (`RoomGraphView`) | `Ui` | yes |
| Atel view search (`AtelView`) | `Ui` | yes |
| Name entry (`NameEntryView`) | `Ui` | yes |
| Save rename (`AnywhereLoadView`) | `Ui` | yes |
| F12 panel: developer save, battle, core speed, record index | `StateOverlay` | yes |
| Setup flow folder path | `SetupFlow` | yes |
| Lua mod panels (`ModPanels`) | own document | no text inputs (labels only) |
| Debug launcher, test helper | `Ui` | no text inputs |

A new document with a text input must call `WatchTextFocus` (the report says so).

## B73 `atel-breaks` overlap

No file is changed by both lanes, so the merge should be clean. On `lane/atel-breaks` the Atel view:
- reads F9 and B, and pad Select and R3, only inside its own input handling while it holds `host.Capture`;
- claims Esc through `PcMenuRouting.EscapeClaimed`.

With this lane, `FpsOverlay` reads F9 through `PressedFree`, and `MapView` opens the room map through
`PressedFree`/`PadPressedFree`. Both are false while the Atel view captures, so F9 can't toggle frame times and R3 can't
open the room map.

**For the lead after both land:** run the Atel view's own self-test, then, with the Atel view open on a line, press F9
and R3. The breakpoint toggles; frame times and the room map stay put.

## Cost

A CPU microbenchmark in the player, inside the hotkey self-test, hidden on x-boss: 10,000 × (`HotkeysFree(host)` +
`PressedFree(host, RoomMap)`) with the room graph search focused. That is the worst case, because the focus walk reaches
a text field.
- 739d340a run: 1.284 ms, 0.064 µs per call.
- eb43a83f run: 0.929 ms, 0.046 µs per call.
- Both: **0 bytes allocated**.

About 20 gate calls a frame is about 0.001 ms of main-thread work, far under the 0.01 ms target. This is not a frame-time
figure, and no GPU or render-thread change is expected, so no x-left benchmark was taken.

## Tests

`FfxuKeysTests` covers:
- the pure rule (captured, text focus, unfocused);
- a real `GameHost` through `Capture`, `CapturePcMenu` and `ForceFocusForTest`, with F7's `allowPcMenu` and the
  key-bind override;
- `IsTextInput` on real `TextField`/`IntegerField`/`FloatField`, read-only fields and the inner input;
- held-at-release blocking by frame for keys and R3.

None is a tautology. The text-focus case uses an override (`TextFocusOverrideForTest`), so `TextFieldFocused`'s walk
over watched panels is proven only live, in the self-test.

## Checks

| Check | On | Result |
|---|---|---|
| `tools/unity.sh check` | 4c7e20ae; again with the fix | `FFXU compile ok` |
| `tools/unity.sh test` | 4c7e20ae | 1279 total, 1272 passed, 0 failed, 7 skipped |
| `tools/unity.sh test` | 739d340a | 1271 passed, **1 failed** (ModdingTests flake, above), 7 skipped |
| `tools/unity.sh test` | **eb43a83f** | **1279 total, 1272 passed, 0 failed, 7 skipped** |
| `--selftest-hotkey-capture --hotkey-real-text` | eb43a83f | PASS (cost and real-path lines above) |
| `--selftest-hotkey-capture --hotkey-walk-through` | eb43a83f | PASS, 45.8 units (before the fix: FAIL, 0.0) |
| `--selftest-room-graph --graph-keys` | 739d340a code without the fix | PASS (70 -> 19 via RightArrow, card to Warp, Esc ×2) |
| `--selftest-room-graph --graph-pad` | same build | PASS |
| `--selftest-controls` | same build | PASS (`-` does nothing, K toggles) |
| `--selftest-ops-cameras=quick` | same build | PASS |
| `--selftest-live-look=live-look-awkward --live-look-awkward` | same build | PASS |
| `tools/xleft.sh sweep 7 15 27` (x-left) | same build | 3/3 PASS, 3 exact, median/worst 6.910 / 9.352 |
| `tools/xleft.sh sweep 7 15 27` (x-left) | **eb43a83f** | **3/3 PASS, 3 exact, 3/3 within 12/255, median/worst 6.897 / 9.126** |
| `python3 -I tools/check-privacy.py` | each commit | `privacy: clean` |

- Every player run was `--devsave=7 --assume-focus --mute`, `FFX_NO_STEAM=1`, hidden on x-boss.
- One graph-keys run I started alongside the hotkey run was refused ("another FFX Unity launch is in progress"). Runs
  after that went one at a time.
- As the lead asked, the four other self-tests were not repeated on the final build. 890b046e changes only the capture
  release, and the walk probe, the hotkey self-test and the sweep cover it.

## Review commits

- 890b046e `lane(hotkey-capture): review: keep game keys live after a captor lets go`
- 739d340a `lane(hotkey-capture): review: gate cost and real text-input probe in self-test`
- eb43a83f `lane(hotkey-capture): review: walk-through probe for held keys at release`

The Unity-resaved `Assets/FFXU/Settings/*.asset` files were restored before each commit.

## Left in `.scratch/`

- `.scratch/hotkey-capture/REVIEW.md` (this file) and `REPORT.md`.
- Review logs were deleted after reading. Run folders were cleaned on x-boss and x-left (`tools/xleft.sh clean`).
