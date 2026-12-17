ready ae0b6b628

# B519 ko-body-stays: report

## What changed

- **`Ragdolls/KoBodyDraw.cs`** (new) holds the pure rules:
  - `Hold(onField, aeonNow, cameIn, ref KoBodyHold)`: one hold for each lying body.
    - If an aeon shows and no one came onto the field for this member, the body is kept.
    - A kept body stays in view and opaque until its member is back on the field with no aeon out.
    - If someone came on for the member while it was off with no aeon out (a Change), the body is marked replaced. A replaced body is the game's to hide, and a later summon does not bring it back.
    - There is no time window.
  - `Opacity`: a held body ignores the game's party fade for an aeon. The game's own dissolves and the fallback death fade still apply.
  - `Kick`: a runner gives a kick along its run with a little lift. It is a share of the runner's speed, at most 22 u/s. Walkers do not kick, and there is a 0.6 s cooldown.
  - `PassesNear`: whether a runner passed within reach of the body this update.
  - `Splashes`: any hit on the aeon, any hit by the aeon, and any hit of 1000 or more push the bodies.
- **`RagdollDirector`** uses these rules for every lying body:
  - Bodies stay drawn and opaque through the summon, the aeon and the dismissal.
  - Yuna's run (and any runner's) kicks them.
  - The aeon's landing sends out a wave.
  - Big hits and splash push them.
  - After the dismissal they lie where the fight left them, and a revive gets up from there.
  - F7 to Classic mid-aeon removes the bodies.
  - Classic is unchanged.
  - `--ragdoll-aeon=before` runs the pre-B519 behaviour, for the red run and the cost baseline.
- **`AeonKoSelfTest`** body mode (`--selftest-aeon-ko=body`) checks every item above live. New switches:
  - `--aeon-ko-body-two` (two KO'd members).
  - `--aeon-ko-body-place=X,Z`.
  - `--aeon-ko-clip`, `--aeon-ko-cost` and `--aeon-ko-f7`.
  - The run also logs the summon gap for each KO'd member.
  - Documented in `docs/dev-tools.md` and `Ragdolls/README.md`.

## Causes

- The game hides the whole party for an aeon (hidden 0x12, alpha 0) and fades it back in after (alpha 0.13 → 1 over 8 updates).
- The director drew lying bodies with the fighter's game alpha, so they vanished while the aeon was out and faded back in afterwards. The "before" run shows this: 15-39 faded frames at alpha 0.125 during the return.
- Nothing kicked or pushed a sleeping body, because runs and landings had no path to the ragdolls.
- **Summon gap, settled from the live logs rather than with a time window.** When the aeon first shows, the KO'd members are still flagged on the field:
  - clip2: aeon at update 2464, battler 0 still on.
  - run11-two: update 1302, battlers 0 and 4 still on.
  - run12-two: update 1372, battlers 0 and 4 still on.
  - So the gap is ≤ 0. Even so, the hold now starts on "aeon out while this member is off and no one came in for it", with no time limit (test `ABodyIsKeptForAnAeonHoweverLongBeforeItTheGameTookThePartyOff`, red first).

## Tests (EditMode, `KoBodyDrawTests`, 23 tests)

| Step | Result |
| --- | --- |
| Red with stubs | 10/17 pass, 7 fail |
| Green | 17/17 |
| Per-body hold tests (aeon KO'd, two KO'd, Change/Escape), red on the old single-flag rule | 17/21, 4 fail |
| Green | 21/21 |
| No-window test, red | 21/22 |
| Green | 23/23 |

Gate results on the merged tree (ffxu-dev merged at ae0b6b628):

- `tools/unity.sh check`: FFXU compile ok
- The filtered run (`Ragdoll|KoBody|KoFraming|AeonKo|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|FrameClip`): 184 total, 183 passed, 0 failed, 1 skipped (exit 0)
  - Before the merge: 184 total, 183 passed, 0 failed, 1 skipped.
- `check-test-filter.py` on the committed merged tree: ok (selects `KoBodyDrawTests`, 23 tests).
- Full EditMode suite (once, merged tree): 6269 total, 6222 passed, 1 failed, 46 skipped.
  - The one failure was `NativeExportsTests.TheInstalledPluginExportsEveryImportedEntryPoint`: this worktree's installed plug-in predated the merge and lacked B506's `ffxu_editor_arena_help`.
  - After `tools/native.sh build linux` + `install-unity linux`, `NativeExportsTests` passed 2/2. No lane code is involved.

## Edge cases: live or by test only

| Case | Live | By test |
| --- | --- | --- |
| One KO'd member (water stage 9,1,0) | **Live**: run7 PASS 7/7 (x-boss); clip2 PASS 7/7 (x-left) | yes |
| Two KO'd members | **Live**: run12-two PASS 9/9 on Omega (34,0,0), x-boss. Both bodies held, the second still lies after the first's revive, kick 22.0 u/s | `TwoBodiesAreHeldEachByItsOwnState` |
| Aeon KO'd | by test only | `ABodyStaysHeldHoweverLongThePartyTakesToComeBackAfterTheAeonIsKod` |
| Escape / Change | by test only | `AMemberTakenOffTheFieldWithNoAeonIsNotHeld`, `ABodyChangedOffTheFieldBeforeTheSummonIsNotBroughtBackByTheAeon`, `ABodyChangedOffTheFieldSoonAfterThePartyIsBackGoesTheGamesWay`, `ThePartyComingBackAfterTheAeonDoesNotCountAsAChange` |
| Underwater | **Live**: 9,1,0 is a water stage (run7, clip2, cost runs) | — |
| F7 mid-aeon | **Live**: run9. "F7 to Classic mid-aeon: the bodies go (0 left)" check ok. The run itself FAILed later: no body after F7 back, and the party did not return within 30 s (see follow-ups) | — |
| Classic unchanged | the director returns early in Classic, as before | — |

## Clip and stills (x-left, clip2 run 20261218-054447-2249119, PASS 7/7)

- **Clip:** `.scratch/ko-body-stays/clip/b519-ko-body-stays-60fps.mp4`.
  - 3271 frames at 60 fps, 1862×1024.
  - Encoded with `ffmpeg -framerate 60`, vertically flipped (the frames are stored bottom row first).
  - It runs from the summon to the revive.
- **Stills** in `.scratch/ko-body-stays/clip/`:
  - `aeon-ko-body-1-ko.png`
  - `aeon-ko-body-2-summon.png`
  - `aeon-ko-body-3-aeon-arrives.png`
  - `aeon-ko-body-4-aeon-landed.png`
  - `aeon-ko-body-5-after-hits.png`
  - `aeon-ko-body-6-dismissed.png`
  - `aeon-ko-body-7-party-back.png`
  - `aeon-ko-body-8-revived.png`
  - `aeon-ko-body-9-up.png`
- Kick in the clip run: 20.9 u/s (6.9 up) from Yuna's run at 60 u/s, passing 1.9 units from the body.
- Opacity: 3042 frames from the summon to the revive, 0 hidden, 0 faded. The game hid or faded the fighter itself on many of those frames.

## Cost while the aeon is out (x-left, `--exclusive`, 9,1,0 with the body on Yuna's run)

| | after (B519) | before (`--ragdoll-aeon=before`) |
| --- | --- | --- |
| frames | 1743 | 1746 |
| main-thread work minus waits, mean / p95 / p99 | 7.064 / 10.188 / 11.467 ms | 7.104 / 10.778 / 11.958 ms |
| render thread mean / p95 / p99 | 1.382 / 1.755 / 1.891 ms | 1.395 / 1.772 / 1.981 ms |
| GPU mean / p95 / p99 | 4.252 / 5.163 / 6.010 ms | 4.269 / 5.264 / 6.137 ms |
| ragdolls a frame (most) | 0.317 ms (2.360) | 0.309 ms (1.445) |
| physics steps | 1268 | 1219 |
| time between frames (beside it) | 16.672 ms | 16.668 ms |

- The cost is flat, within noise.
- The ragdolls' own time is +0.008 ms a frame.
- There are 49 more physics steps, because kicked bodies are awake longer.
- The higher "most" (2.36 ms) is the one frame where the kick wakes the body.
- The "before" run FAILs the opacity check (15 faded frames) and the kick check (0 kicks), as expected.
- "GPU during the run:" lines from xleft.sh:
  - after: `others 0.8% on average, 1.4% at most (05:52:01 gnome-shell:1.4), over 57 samples; GPU busy 22% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 18% on average, 29% at most`
  - before: `others 0.9% on average, 1.6% at most (05:53:37 gnome-shell:1.6), over 57 samples; GPU busy 22% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 18% on average, 24% at most`

## Follow-ups

1. **F7 back to Remastered while the aeon is out brings no body back** until the party returns (run9: "no body within 10 s"). The bodies go on F7 as the brief asks. Re-falling them on F7 back needs the fall state kept across the look switch.
2. **Stage 9,1,0 with `--party=01000405ff020306`:** the third member has no formation slot and stands at (0,0,0). Its fall makes `EnsureWorld` lower the shared floor to 0 for every body. This is a test-stage artefact, older than B519. The two-KO run uses Omega (34,0,0). A real fix would give each body its own floor, or ignore falls from an actor with no place.
3. **Aeon KO'd and Escape/Change are covered by rule tests only.** A live switch for each would need a fight the aeon loses (Escape, or Change to a reserve member while one is KO'd).
4. **x-left runs need `--assume-focus`.** The player lost focus there once. All x-left runs here used it.
5. The pre-merge full suite (03:48) had one failure, a USS `line-height` warning in `UssStyleSheetTests` (ffxu-sphere-grid.uss), not this lane's code. It did not recur on the merged tree.
