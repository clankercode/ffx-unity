ready 75bbf3059

# B465 plain-label-key-icons

## Changes
- **One shared path.** `MessageView.Clean` still returns `[X]` text and records each key's span with
  `KeyRunText.Remember`, a locked registry capped at 1024 that also stores the trimmed form. Every `UiText`
  cache goes through `Clean`. The shared setter `Ui.Text` (564 callers) calls the new `KeyRunLabel.Show`:
  glyph runs, `KeyRunText.Wrap` lines, badges placed by `KeyRunText.Place` (now shared with MessageView) and
  painted with Painter2D, rounded in Remastered and square in Classic. It follows the look and the device. Text
  without keys stays plain, and FFXU's own `[Esc]` is untouched.
- **Census**: battle help, results, Esc/Status/Summon help, Scan and battle tutorials, all `Ui.Text` labels.
- **Self-test**: `--selftest-button-prompt --prompt-help`. Docs are in `Runtime/UI/README.md` (B465 section)
  and `docs/dev-tools.md`.

## Tests
- Fail-first with the `Ui.Text` hook off: 10 run, 1 passed (the `Clean` test), 8 failed, 1 inconclusive.
- After the fix, the brief filter plus `KeyRunLabel`: 106/106.
- After merging ffxu-dev: compile OK, filter + FoldMark|ModActions 146/146.

## Pictures (x-left, title screen, no save)
`stills/help-{remastered,classic}-{keyboard,xbox,playstation}.png` and two zooms, all read. Each key is one
badge on the baseline (C/V, B/Y, ○/Δ), with no `[X]`. Self-test PASS.

## Cost
Steady state allocates nothing: a repeat of `Ui.Text` and a relayout both allocate 0
(`ShowingTheSameTextAgainAllocatesNothing`). The fast path for text without keys is one `IndexOf('[')` plus a
class check. Per-update battle help decodes only when the game update changes, as before. `Remember` copies
one span array per keyed decode, and the paint runs only on a repaint. No frame measurement: per-frame work is
unchanged apart from these checks.

## Follow-ups
- In "V: Display Status" the colon touches the badge edge. B403's run padding does the same in message
  windows, so a shared spacing tweak would fix both.
- A label that sets `.text` directly instead of calling `Ui.Text` would still show `[X]`. The census found
  no game-text label doing that.

## Owner check
Help lines show key badges, not `[X]`: battle Trigger/Reels help and the Esc menu's "[key]: Display Status".
Check both looks (F7) and a pad: the badge sits on the text line and follows the device.

## Lua-first
This stayed in C#. It is the core text path (`MessageView.Clean`, the shared `Ui.Text` setter for 564
callers, UI Toolkit `generateVisualContent` painting) and runs per update. It is not a mod-facing UI
element.
