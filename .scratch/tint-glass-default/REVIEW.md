land
reviewed head 03706c806

Lead quick review (owner asked for a quick review before merge, 2026-12-14).
- Diff: `track_tint` default true in the settings row, the `cfg` fallback and `mod.toml`; the BossBarsApi14Tests
  assertion now expects TintedGlass and checks that `track_tint=false` gives plain Glass. Nothing else changed.
- Saved settings keep whatever the player chose (defaults are not written); the owner's own boss-bars settings
  already have `track_tint = true`, so no migration is needed.
- Lane checks: `tools/unity.sh check` ok; EditMode `BossBar|Modding|HudAnim` 158/158.
- Owner check: try in build 182: a boss fight's bar track is washed with the boss's colour by default.
