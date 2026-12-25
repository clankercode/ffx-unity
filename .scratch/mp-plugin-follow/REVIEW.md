land

# mp-plugin-follow: review 2 (review 1's findings 1-7)

Reviewed at b6ea19616, the fix diff e9c7f8ad7..b6ea19616 (Opus 5.6, independent). 0 blockers, 0 majors, 2 new minors.
Neither minor has to be fixed before landing.

All seven findings are dealt with: six fixed, and number 4 is written up for the integrator, as review 1 asked.
I found no regression. `tools/unity.sh check`, which review 1 could not finish, ends with exit 0.

`follow.lua` below is `StreamingAssets/mods/multiplayer/lib/follow.lua`. Nothing loads it yet.

## Review 1's findings

| # | State | Evidence |
| --- | --- | --- |
| 1 Major: no random battles without a host | fixed, `follow.lua:58` | Reason 2 keeps them off for 20 s; after the fallback and reason 6 they are back on the next frame, in Co-op, Fiend Master and Hunt. Off again when somebody hosts |
| 2 Hunt pin on the host | fixed, `:96` | The pin is ignored and the first player who does not host hunts, also when the pinned hunter becomes host |
| 3 Offer during a handover | fixed, `:120` | No offer, no banner and no jump for reasons 1-7, also for a press before the next frame; the 2 s start again afterwards |
| 4 Two owners of one switch | in REPORT.md | The warning is right: `fiends.lua:766` and `:858` in `mp-plugin-fiends` still call `set`, and `hunt.lua` there still believes a pin on the host |
| 5 Price of settings | fixed | Four shapes of 4 KiB are tested, `[1,1,...]` among them. `wiring.diff` prices unread settings by size; the flood tests peak at 17,957 of 18,000 steps with a string and with a list |
| 6 Toast | fixed, `:251` | "Multiplayer: <reason>."; the test puts it through FFXU's own cutting, with a 24-letter host name too |
| 7 Untested changes | fixed | Tests for the replay, the wait after a jump and `drop()` are there; each fails when I put the fault back |

The new tests on the old library: 13 cases fail, the same 13 as in the lane's log.

## New findings

**1. Minor: no test for a guest's battles while the host is paused (reason 7).** Of 15 faults I put into a copy, 14 were
caught. `reason >= NO_HOST` in line 58 was not. The code is right: in my probe reasons 1, 3, 4, 5 and 7 all keep a guest's
battles off. **Fix, any time:** run those reasons through the suppression test as well.

**2. Minor: a host keeps their own random battles during a handover.** The relay's document, section 7, wants them off for
everyone in reasons 1-5 and 7. Review 1 said so inside finding 3 but asked for no fix. REPORT.md says that the round covers
all of review 1 and does not mention this. It lasts seconds. **Fix:** decide it together with the single owner of the switch
(finding 4), or add a line for the integrator.

## What I tried beyond the lane's tests

All in a scratch copy, with the lane's quick runner:

- **Random rooms with handovers**, which review 1's runs did not have: 10 runs of 6,000 frames, 34,610 of them with a
  handover pending and 10,159 without a host. In every frame suppression matched a rule I wrote from the document, no
  offer stood that was not allowed, and there were 0 jumps.
- **Joining a room that already has no host**, with visible fiends on, in all four modes: battles are never turned off.
- **The jump:** `field.warp` is still called in one place, `follow.lua:247`, in `accept_jump`.

## Checks

| Check | Result |
| --- | --- |
| `git status --short`, before and after | clean, HEAD b6ea19616 |
| `python3 -I tools/check-privacy.py` | clean, exit 0 |
| `tools/check-test-filter.py --base 8367fbdb4` with the brief's filter | ok, exit 0 |
| `tools/unity.sh check` | **"FFXU compile ok", exit 0**, 0 `error CS` lines; in the editor, after 25 minutes in the queue |
| `tools/unity.sh test EditMode` with the brief's filter | **exit 0: 250 cases, 247 passed, 0 failed, 3 skipped.** `MultiplayerFollowTests` 73 of 73 |
| Scope | the fix touches `follow.lua`, its test and REPORT.md; the lane is still the same 5 new files |

The 3 skipped are `MultiplayerModTests` that need a relay program or its vectors. The step figures in REPORT.md came out the
same in my Unity run. Logs: `.scratch/unity-CompileAll.log.BcsdpWeD`, `.scratch/unity-EditMode.ngQCP72t.xml`.

## Not verified

- `wiring.diff` in Unity. In the quick runner 22 flood and presence cases cannot run, wired or not (a missing Unity
  method). Wired there is one more, `SettingsAtTheRelaysLimitsDoNotFillTheInboxWhileOthersWalk(10,16)`, with the same error.
  REPORT.md names it; run it in Unity when `main.lua` is wired.
- The game, two players over a relay, the native side of API 63, and the banner on screen.

REPORT.md has 436 words by `wc -w`; the rules allow 400.
