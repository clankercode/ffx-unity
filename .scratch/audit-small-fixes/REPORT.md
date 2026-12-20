ready ad3265668

B575 audit-small-fixes: items 1 and 3 fixed (one commit each), 2 answered, 4 not solved.

**1. Arena hints, fa85124dd.** The footer's hint label has no width of its own, so its lines were broken inside its own width: that of the short line shown before it (the fiend list's Back), then again at each narrower width the broken lines left, down to two letters a line. Shared rule (`KeyRunLabel`): a label exactly as wide as its text breaks its lines inside the room its parent leaves it; broken lines stay while the room stays. Census (`HintRowCensusTests`): the 12 FFXU screens with a hint row at UI 0.85/1/1.25, 16:9 and 21:9; none was squeezed.

**2. "|||"** is Roman numeral III: the game's US text holds "Way of the Gatekeepers I/II/III" as capital I letters (bytes 58, 58 58, 58 58 58). No change.

**3. Flee the urn, 796af4d51.** New `flee` action (the game's Flee, else Smoke Bomb; no cheat) and two default-profile rules after `auto_revive`: `urn_flee` (`urn_battle + mod_off:magic-urn-helper`) and `urn_hold`. Choices: the rules fire every turn until the escape lands; with `magic-urn-helper` on the profile stands back and vanilla decides ; outside an urn battle both are passed over silently; a saved older `default.txt` is kept and needs Restore defaults. `ffxu.mods.enabled(id)` is mod API 55 (B580 brings 54; this lane stays at 55). The rule first never fired (a Lua pattern has no alternation); found with a local liblua 5.2 harness.

**4. Airship music: not solved, no cause found.** Release 271's player on x-left, developer save 108: the airship-boarding self-test passed, audible. `--audio-log` logged one command (0x33) in the whole run, none for music, on the title, in Sin or on the airship, so it cannot show music here. `--audio-bus-dump` starts only inside the media self-test, which cannot ride with the airship self-test; xleft's headless runs always pass `--mute`. Evidence: `.scratch/audit-small-fixes/item4-airship-audio.txt`. Next: a bus dump in a plain run on the bridge (map 194) and the deck.

**Checks** (merged tree ad3265668, ffxu-dev merged): `tools/unity.sh check` exit 0; `tools/check-test-filter.py` ok; `tools/unity.sh test EditMode "KeyRunLabelTests|HintRowCensusTests|Arena|KeyRunText|KeyHint|HintLine|SmartAutobattle|Autobattle|Modding|AbilitiesUnlearn|CaptureFloat|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: 684 passed, 0 failed, 1 skipped of 685 (`.scratch/audit-small-fixes/test-merged-results.xml`). Fail first: item 1 with the old rule, 16 of 36 cases not passed; item 3 with the old mod files, 4 of 24 failed.

**Pictures**: none of mine. Owner reports (main tree, not read by me), under `.scratch/`: `owner-2026-12-20z/reports/2026-12-17_1429_nagi07/`, `.scratch/owner-2026-12-17e/reports/2026-12-17_2014_bika00/`, `.scratch/owner-2026-12-18h/reports/2026-12-18_1345_nagi05_a/`, `.scratch/owner-2026-12-16i/reports/2026-12-16_1935_hiku08/` (their `screenshot.png`, `map.png`).
