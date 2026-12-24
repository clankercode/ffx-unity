ready 77588dc48

# ui-api66-foundations

Four UI API 66 parts, in new files only: theme table, field schema and spec check, question box, clipboard gate. **Nothing calls them yet.**

## After Review 1

All 12 findings are fixed, each with tests.

| # | Commit | Fix |
|---|---|---|
| 1 | 64d10c81d | `text_input` takes `width` |
| 2 | cfa6d1ce8 | focus goes back to the marked button each tick, except under the bug report |
| 3 | 22e7b952a | formats as Lua takes them; `%0-5d` goes too |
| 4 | c0010a2fb | NaN, bad ranges, empty `options`: errors. A pick that is not there: logged once |
| 5 | 386f0f1ba | `selected`, and `collapsed` under a label, need an id |
| 6 | f496390b0 | cut rows: logged once, counted in `ModUiSpecItem.Cut` |
| 7 | bc4f1b41d | the same key twice, and Escape: errors |
| 8 | fab50d6ef | a title that draws as nothing is refused |
| 9 | b26b51bff | Up/Down, d-pad and both sticks scroll the text |
| 10 | 77588dc48 | a copy is charged by length; one a press |
| 11 | 14aae3fbc | tags, fillers, selectors and format marks are dropped |
| 12 | 6e361066c | no `chart` alias |

- **Red:** the final tests on the code of 4002dcab9: 60 failed, 193 passed. Three signatures were stubbed so that they compile (`fix1/red.stubs`).
- **Green:** the brief's 15-part EditMode filter at 77588dc48: 348 passed, 0 failed (theme 23, schema 173, confirm 58, clipboard 22).
- `tools/unity.sh check`, `check-test-filter.py`, `check-privacy.py`: exit 0. Only the tip was built, not each commit.

**Not run:** a player, IL2CPP, the whole suite. Nobody has seen the box or the theme on a screen.

## For the lane that connects them

1. Wrap handlers the player causes in `ModPlayerHandler.Enter(mod.Id)`, game events in `Enter(null)`. Else `confirm` and `clipboard.set` always refuse.
2. Call the box's `Attach`, `Tick` each frame, and `ModStopped` on stop and reload.
3. **These read the devices themselves, so each must skip while `ModUiConfirm.HasKeys`:**
   - `PauseView.ReadOpenInput`: one Enter would also press the menu row underneath.
   - `NameEntryView.Tick` / `PollInput`: Enter would submit the password underneath. Or refuse `confirm` during name entry.
   - `Ui.ReadStoppedKeys`: also pass `hidden = true` to `Tick` while the game is stopped.
   - `ModWindows.Keys()` (`on_key`): goes by `_hover`, which a `PointerLeaveEvent` clears. Verify that the box's layer causes one; nobody has.
4. Use `ModUiSpecCheck` for api 66 and up only: it is stricter (`disabled = 1` is an error). Set `Budget` and `ImageRefused`. Draw "N more" from `Cut`.
5. Pass `mod.Budget` to `ModClipboardGate.Call`; with null a copy is free.
6. `ModUiLook.TryColor` has the new gold, `ModColors` the old one.

## To decide

- Classic's colours were chosen by contrast ratio. They need a look in a gallery.
- The smallest text, 14 units, is 11 real pixels at 720p.

Left in `.scratch/ui-api66-foundations/`: report, review, `impl.txt`, first-round logs, and `fix1/` (red, check and green logs, verdicts, stubs).
