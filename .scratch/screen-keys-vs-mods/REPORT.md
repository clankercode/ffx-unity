ready a0fb91535

# B569 screen-keys-vs-mods: REPORT

Cause: T and G were in no table as the Sphere Grid's, so a mod's pause key took T.

## What changed

- `FfxuKeys.ScreenKeys` registers 18 screen keys (grid T, G, NumpadPlus/Minus; menus Enter, NumpadEnter, Space,
  Backspace; airship list Digit1-5, Numpad1-5), so `ModConflict` refuses a mod's bind naming the screen and the
  screen keeps its key.
- `SphereGridView`: T and G act only while they are the grid's, and its labels name them only then.
- Smarter Autobattle's pause choices are P, Y, L, Numpad0: it gets Y with all bundled mods on (Step: L, Mix Tracker
  has O), and its panel names it.
- Self-tests: `--selftest-sphere-grid=stats` taps T; new `--selftest-smart-autobattle=pausekey`.

## Census

645 Runtime files (less `Debug/`, `SelfTests/`, `*SelfTest.cs`), 278 raw key reads, 17 listed keys: all held for
FFXU. A new unclaimed read, or an ungated "[T]"/"[G]" in the grid, fails `ScreenKeyRuleTests`.

## Checks

- Fail first (fix removed): exit 2, `test2.log:1367`; six failed: the three `ScreenKeyRuleTests`, two
  `ModdingTests` (since merged) and the stats-label test.
- `tools/unity.sh check`: ok. `tools/check-test-filter.py`: ok, selects all 3 classes.
- `tools/unity.sh test EditMode` with `SphereGrid|ModKeys|FfxuKeys|Modding|SmartAutobattle|ScreenKeyRule` plus the
  rule guards: 705 run, 704 passed, 0 failed, 1 skipped (needs the game).
- `tools/unity.sh build linux64`: 0 errors.
- Live on x-left (headless, developer saves, `--mods`), both exit 0:
  - stats self-test, devsave 109: "stats key T free=True", title "Grid Stats [T]"; two taps of T close and reopen
    the panel. PASS.
  - pausekey self-test, devsave 7: P and O refused, Y and L bound; "pause key Y, panel says 'Pause [Y]'". PASS.

## Decisions

- Y and L: first free choices. Debug tools stay out (they capture the keyboard).
- **Owner's next build:** a mod key saved in the player's `settings.toml` that is now refused leaves that action
  unbound until rebound in Settings > Controls.
- EditMode cannot press a real T (Input System 1.20.1 editor update); the live self-test does.

## Pictures (game frames, never commit)

`.scratch/screen-keys-vs-mods/shots/`: `grid-stats-1-collapsed.png`, `grid-stats-2-expanded.png`,
`smart-ab-pausekey-{panel,paused,resumed}.png`.

## Left

- Evidence: `.scratch/screen-keys-vs-mods/logs/`. Run folders removed on both boxes; no player running; `ffxu-dev`
  6e9d81eb7 is in HEAD.
- `CapturePng` in the smart-autobattle self-test writes no file extension.
- Owner check to add: mods on. Sphere Grid: T opens Grid Stats, title "[T]". Smarter Autobattle's panel names its
  pause key, and it pauses.
