ready 748fde6f3

# B346 tint-glass-default

## Changed
- `mods/boss-bars/main.lua`: `track_tint` row `default = true`; fallback `cfg("track_tint", true)`.
- `mods/boss-bars/mod.toml`: `[settings] track_tint = true`. The prompt did not name this file, but it is the
  third place that held the old default, and the manifest value is what the host seeds from, so it had to change.
- `Tests/EditMode/BossBarsApi14Tests.cs` (`BundledBossBarsUsesCinzel...`): it pinned the old default
  (expected plain `Glass`). It now expects `TintedGlass`, then sets `track_tint=false` through
  `SetModSettingValue` and expects plain `Glass`, which covers the off path.
- No other test, doc or README names the old default (`docs/modding.md` only lists the `tinted_glass` style).

## Settings-store finding
`ModHost.Settings()` starts from the manifest `[settings]` table, then merges the saved per-mod file, then the mod
folder's `settings.toml`. The per-mod file is written by `SaveModSettingsFile`, only from `SetModSetting` (when the
player changes a row). Nothing writes defaults on first run, and the file lists every declared key at that point.
- A player who never touched Boss bars settings gets the new default.
- A player who changed any boss-bars row has `track_tint = false` saved, so they keep `false`. The new default does
  not reach them.
- No migration added. The store has no one-line hook for that.

## Tests
- `tools/unity.sh check`: compile ok.
- `tools/unity.sh test EditMode "BossBar|Modding|HudAnim"`: 158 total, 158 passed, 0 failed.
  The first run failed 1 (the pinned old default above); the second run passed after the test change.

## Owner check
try in build NNN: boss bars, Settings > Mods > Boss bars. "Tint glass to boss" should be on for a fresh profile and
the boss bar's glass track should take the boss's colour. If you changed any boss-bars row before, the row may still
read off from your saved file; switch it on once.
