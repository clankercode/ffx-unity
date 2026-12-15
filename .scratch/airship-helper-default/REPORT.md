# Lane `airship-helper-default`: report

**Request (the owner, 2026-12-15).** Airship Helper on by default; "show passwords" off by default, for a
no-spoilers start, keeping the button that reveals passwords and unlocks.

## What was built

- Bundled `airship-helper`'s `mod.toml`: `enabled = true` (was `false`).
- `show_passwords` was already off by default (manifest, declared default, start-up value): unchanged, as is
  `main.lua`: **Show passwords**, Esc › Mods and the Settings › Mods switch still reveal passwords; both Unlock
  buttons remain and need **Allow cheat mods**.
- No saved choice: the helper is on. A saved choice wins (off, or "Show passwords" On).
- `ModdingApi17Tests`: manifest expected on; three tests pin "runs without a saved choice", "stays off when switched
  off" and "passwords hidden until switched on".
- `AirshipHelperSelfTest` no longer rewrites the manifest; `ModsUiSelfTest` flips the card both ways and restores the
  starting state.
- `docs/modding.md`; owner check 339; owner check 324 rewritten (it said "Turn on Airship Helper", which now
  switches it off).

## Checks

1. RED, `tools/unity.sh test EditMode 'ModdingTests.Api17'`, manifest untouched: 13 run, 3 failed on "on from the
   start".
2. Mutation (`show_passwords = true` on purpose), same command: 2 failed, the old password test and the new one.
   Reverted.
3. `tools/unity.sh test EditMode 'ModdingTests|BattleInfoTests|HudAnimAvoidanceTests|UiWarmGlyphsTests'` (every class
   that loads the bundled mods folder): 211 passed, 0 failed; 217 passed on `df50b7821`, after two merges of
   `ffxu-dev` (a third, docs only, followed). `tools/unity.sh check`: compile ok. `build linux64`: Succeeded
   (0 errors).
4. Live on x-left, headless, 1280x720, fresh data folder per run (before the merges):
   `tools/xleft.sh --host x-left run --headless --size 1280x720 --timeout 240 -- ...`
   - `--selftest-airship-helper=shot-only --devsave=108 --mods --assume-focus`: `1 of 1 running` with no saved
     choice, `PASS`. `shots/navmap-1280x720-fresh-data-default-on.png` shows rows `Pw #1` to `Pw #3`, **Show
     passwords** and both Unlock buttons. A first run stalled in its walk (cold import cache); the second passed.
   - `--selftest-mods-ui --devsave=7 --mods --assume-focus`: PASS (`4 of 9 running`).
     `shots/settings-mods-closed-1280x720-default-on.png`.
5. `python3 -I tools/check-privacy.py` after each `git add`: clean.
6. Review (glm-5.4): one blocking finding, owner check 324; fixed in `c986f63ad`.

Evidence: `results/`, `shots/`, `REVIEW.md`.

## Not done

- Search coordinates and destination names still show with the passwords hidden. Hiding them too was not asked.
- The Airship Helper card has no description line and is now the first card on Settings › Mods.
- Each `OWNER-CHECKS.md` merge conflicted (337, then 338, taken meanwhile); this lane's item is 339.
