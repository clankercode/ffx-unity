ready 66627050b029a4b69d76b9e26d53606c88b2ffaa

# ui-api66-foundations

Four UI API 66 parts, in new files only. **Nothing calls them yet**: no mod can use them until ModHost and ModWindows do.

| Commit | What |
|---|---|
| 30e0eeb43 | `ModUiTheme.cs`: one colour table, both looks; roles, sizes, shared label column |
| e8a921137 | `ModUiSchema.cs`: field table, whole-spec check, unknown-field log, ask rule |
| dde643baa | `ModUiConfirm.cs`: question box; `ModPlayerHandler.cs`: the "player caused it" guard |
| 66627050b | `ModClipboardGate.cs`: `ffxu.clipboard.set` |

## Checks

- `tools/unity.sh check`: FFXU compile ok, exit 0.
- `tools/unity.sh test EditMode`, the brief's filter plus `AirshipFixesB572Tests|ScreenKeyRuleTests|UiWarmGlyphsTests`: exit 0, 273 passed, 0 failed (theme 23, schema 132, confirm 47, clipboard 15). It ran before the last two commits, on the same sources.
- `check-test-filter.py` and `check-privacy.py`: exit 0.
- Dry merges with lane/mod-ui-repairs (f528aaaa5) and ffxu-dev (4e04ffcb4): no conflict.
- Fail-before was a compile failure (missing types) for each item, not a failing assertion (`impl.txt`).

**Not run:** a player, IL2CPP, the whole suite. Nobody has seen the box or the theme on a screen.

## For the lane that connects them

1. Wrap every handler the player causes in `ModPlayerHandler.Enter(mod.Id)`: clicks, changes, keys, menu rows. Wrap game events in `Enter(null)`. Without this, `confirm` and `clipboard.set` always refuse.
2. Call the box's `Attach`, `Tick` each frame, and `ModStopped` on stop and reload.
3. **The Esc menu must skip its keys while `ModUiConfirm.HasKeys`** (`PauseView.ReadOpenInput`). Otherwise one Enter answers the question and presses the menu row under it.
4. Use `ModUiSpecCheck` for api 66 and up only. It is stricter than today: `disabled = 1` and `size = "15"` are errors. Set its `Budget` and `ImageRefused`.
5. `ModUiLook.TryColor` gives the new gold. `ModColors` keeps the old one for older mods.

## To decide

- Classic's colours were chosen by contrast ratio, not by eye. They need a look in a gallery.
- `chart` is read as another name for `flow`: the brief lists it, the requirements define no such kind.
- The smallest text is 14 units, because 100% draws at 0.8. That is 11 real pixels at 720p.

`docs/modding.md` is unchanged, as the brief asked.

Left in `.scratch/ui-api66-foundations/`: this report, `impl.txt`, the cited logs, verdicts and `final-checks.txt`.
