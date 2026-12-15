# Lane `airship-helper-default`: report

**Request (the owner, 2026-12-15).** Airship Helper on by default; "show passwords" off by default, for a
no-spoilers start, keeping the button that reveals passwords and unlocks.

## What was built

- Bundled `airship-helper`'s `mod.toml`: `enabled = true` (was `false`).
- `show_passwords` was already off by default (manifest, declared default, start-up value): unchanged. `main.lua` is
  untouched: **Show passwords**, Esc › Mods and the Settings › Mods switch still reveal passwords; both Unlock
  buttons remain and still need **Allow cheat mods**.
- A player with no saved choice gets the helper. A player who switched it off keeps it off; a data folder that saved
  "Show passwords" On keeps it.
- `ModdingApi17Tests`: manifest expected on; three tests pin "runs without a saved choice", "stays off when switched
  off" and "passwords hidden until switched on".
- `AirshipHelperSelfTest` no longer rewrites the manifest; `ModsUiSelfTest` flips the card both ways and restores the
  starting state.
- `docs/modding.md`; owner check 338.

## Checks

1. RED, `tools/unity.sh test EditMode 'ModdingTests.Api17'`, manifest untouched: 13 run, 3 failed on "on from the
   start".
2. Mutation (`show_passwords = true` on purpose), same command: 2 failed, the old password test and the new one.
   Reverted.
3. `tools/unity.sh test EditMode 'ModdingTests|BattleInfoTests|HudAnimAvoidanceTests|UiWarmGlyphsTests'` (every class
   that loads the bundled mods folder): 211 passed, 0 failed, before and after merging `ffxu-dev`.
   `tools/unity.sh check`: `FFXU compile ok`. `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
4. Live on x-left, headless, 1280x720, a fresh data folder per run:
   `tools/xleft.sh --host x-left run --headless --size 1280x720 --timeout 240 -- ...`
   - `--selftest-airship-helper=shot-only --devsave=108 --mods --assume-focus`: `1 of 1 running` with no saved
     choice, `PASS`. `shots/navmap-1280x720-fresh-data-default-on.png`: rows `Pw #1` to `Pw #3`, **Show passwords**,
     both Unlock buttons. The first run stalled in its own walk on the cold import cache
     (`waiting for map=374 level=/map/hiku/hiku19/`), after the mod had loaded; the second passed.
   - `--selftest-mods-ui --devsave=7 --mods --assume-focus`: PASS, `4 of 9 running`, `Airship Helper card verified
     (flips in place both ways, Bool ChoiceRow, LayoutReport)`. `shots/settings-mods-closed-1280x720-default-on.png`.
5. `python3 -I tools/check-privacy.py` after each `git add`: clean.

Evidence: `results/` (four results XML, `checks.txt`), `shots/`.

## Not done

- Search coordinates and destination names still show with the passwords hidden. Hiding them too was not asked.
- The Airship Helper card has no description line and is now the first card on Settings › Mods.
- Merging `ffxu-dev` conflicted in `OWNER-CHECKS.md` (both added 337); this lane's item is 338.
