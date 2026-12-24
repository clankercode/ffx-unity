ready 1dadf28c6cc1d7ae73f9d2ae7f35f94e63411cea

# mp-plugin-follow: guests without random battles, and following the host

`lib/follow.lua` and `MultiplayerFollowTests.cs` (73 cases). Nothing loads the library yet: `main.lua` and `mod.toml` are
untouched. Fix round 1 (b1c2ff9b9, 1dadf28c6) covers all of review 1.

| # | Fixed | Test, red before |
|---|---|---|
| 1 | No host (reason 6): guests get random battles back | `ARoomLeftWithoutAHostGivesThemBack` |
| 2 | A Hunt pin on the host counts for nothing | `AHunterIsNotToldWhereThePreyIs` |
| 3 | No offer while any handover is pending | `NothingIsOfferedWhileItIsBeingSettledWhoHosts` |
| 5 | Settings priced in their dearest shape | `TheWorstFramesStayUnderTheLimit` (a measurement, never red) |
| 6 | Toast: "Multiplayer: <reason>.", without the host's name | `ARefusedJumpsReasonIsOnTheOneRowOfAToast` |
| 7 | Replay, wait after a jump, `drop()` at once | Red only with the fault put in |

13 cases were red before the fix. All 30 deliberate faults are caught now. The game's longest refusals still lose their end.

## For mp-plugin-integrate

- **`ffxu.encounters.set` needs ONE owner.** `follow.lua` and `fiends.lua` both call it: when fiends stop, `fiends.lua`
  undoes our "off" for good, and guests get random battles. Route both through one function.
- **`hunt.lua` in `mp-plugin-fiends` still believes a pin on the host.** Change it too.
- **`mod.toml`:** `api = 65`, `shared_battle = true`. Land API 63 first.
- **`wiring.diff`** (a trial, not committed) prices unread settings at 2,500 + 3/4 a byte, else 900, also where a member or
  host change makes the library read them. It does not draw the banner.
- **F10 is FFXU's Settings key:** `bind()` falls back to 8, 7, 6.

## Steps

| 4 KiB of settings each frame, Hunt of 16 | Alone | Host elsewhere and other members too |
|---|---|---|
| One long string | 2,897 | 4,356 |
| `{"x":[1,1,…]}` | 4,925 | 6,384 |
| `[1,1,…]` | 4,952 | 6,411 |

The last column is over the 5,000 first asked for; the test holds it under 6,500.

Flood tests of `main.lua` (limit 18,000), string / list: not wired 17,854 / 17,854; old diff 17,951 / **18,729**; new diff
17,957 / 17,957. (Quick runner, outside Unity.)

## Checks, on 1dadf28c6

- `tools/unity.sh check`: compile ok, exit 0.
- `tools/unity.sh test EditMode` with the brief's filter: 250 cases, 247 passed, 0 failed, exit 0. The 3 skipped are
  `MultiplayerModTests` that need a relay program or its vectors.
- `check-test-filter.py --base 8367fbdb4`: ok. `check-privacy.py`: clean.

## Not verified

The game, two players over a relay, API 63's real calls, the banner on screen. Wired,
`SettingsAtTheRelaysLimitsDoNotFillTheInboxWhileOthersWalk(10,16)` needs Unity: run `MultiplayerMod|MultiplayerPresence`.

Left in `.scratch/mp-plugin-follow/`: `wiring.diff`, `fix1-*` (evidence), `harness/`.
