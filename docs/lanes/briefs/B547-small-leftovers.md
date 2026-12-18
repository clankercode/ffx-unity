# B547 small-leftovers: five small code follow-ups from recent lanes

Code-only lane. Each item is from BACKLOG; fix each with a test where it is code.

1. B536: an empty-name close log prints an empty suffix (gear exchange close log): print nothing or "(no name)".
2. B506: `arena-helper/window.lua` "row N" fallback wording disagrees with its docs; make them say the same.
3. B535: `EnemyEditorView` LiveMapId uses the same encounter key B535 fixed for the region window; move it onto the
   shared tracker (one lookup for both).
4. B526: the under-minimap memory is not reset on a room change: reset it, with a test.
5. B528: B497's free-camera indicator disagrees with the battle camera bar; make the indicator read the same state.

Lanes B537 (arena-helper counts) and B538 (mod window collapse) run at the same time: keep item 2 to the fallback
wording only, and merge ffxu-dev before ready.

## Checks

- `tools/unity.sh check`; check-test-filter; EditMode with `GearExchange|ArenaHelper|EnemyEditor|Minimap|FreeCam|BattleCameras|AllocationWindowsRuleTests|UiOrderTests`.
- No live run needed unless a fix changes what's drawn (then one still each on x-boss hidden,
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/small-leftovers`).
