land with follow-ups
reviewed head 4894a14d2c04eff44bd44d08d4508b5cac1d2268

# B519 ko-body-stays: review

Lane ready ae0b6b628, implementer report e23fe6953. ffxu-dev had moved past the
lane base, so I merged it first (6668b8dbe, clean, both sides kept) and reviewed
the merged tree. One code fix of mine is on top (4894a14d2, below). Verdict:
land with follow-ups. The dismissal picture question settles in the lane's
favour; the one real bug class found (follow-up 2, shared floor) is fixed here;
follow-up 1 (F7 back) is not a one-line fix and stays a follow-up.

## The lead's picture question (6-dismissed / 7-party-back)

Verdict: the body is not gone and does not blink at the hand-back. It is simply
not in the game-camera frame in those two stills. Numeric proof from
`clip2.log` (the clip2 run, PASS 7/7):

- Shot 106 (6-dismissed, upd 3519): `c001#0 drawn True (flag True, hidden 0x0,
  alpha 0.13); root Actor c001 active True at (-18.1, 108, -87.4) override yes;
  ragdoll rig yes hips (-18.1, 122.9, -87.5), motion 2.2; party 0:hp0/520/KO`,
  and `shot 106 ... (upd=3519, rootActive=True, matAlpha=1.000)`.
- Return ticks upd 3525/3526/3531: alpha 0.88 -> 1.00, override yes, rig present,
  hips (-18.0, 122.9, -88.0) -> (-17.9, 122.9, -88.3).
- Shot 107 (7-party-back, upd 3565): `rootActive=True, matAlpha=1.000`; the check
  lines read "the KO'd member's body stayed through the aeon and is back with
  its actor: hips 0.42 from its root" and "the body still lies where the aeon
  fight left it: 14.2 from its place at the dismissal".
- Opacity counter over the whole summon -> revive window: 3042 frames, 0 hidden,
  0 faded, least 1.000, while the game hid or faded the fighter on 1760 of them.
- Revive tick upd 3591: rig still present, hips (-16.4, 124.3, -103.3); the
  revive gets up at (-5.1, 108, -101.9), 0.0 from its hips as it lay.

So the body lies at world hips about (-18, 123, -87) while the standing party
frames right and Sinspawn Echuilles fills centre-left: behind/beside the boss,
outside the frustum after dismissal. Clip frames 38/44/47/50 extracted from
`.scratch/ko-body-stays/clip/b519-ko-body-stays-60fps.mp4` to
`.scratch/ko-body-stays/review-frames/` show the same: the camera never pans to
the body after the dismissal.

New still with the body in view at party-back: not obtained. `BodyShot` has no
camera control, and the game's camera is the game's own at the dismissal; I did
not add a shot-triggered free-cam move to a self-test for a picture the numbers
already settle. The named frames above are the proof; the owner check below
covers seeing it live.

## Findings by prompt item

1. **Lifecycle.** Sound. The hold ends at revive (`Rise` clears KeepShown/
   HoldOpaque and resets InView), and at battle end / Escape / room change /
   load / F7-to-Classic / ragdolls-off via `Before()` -> `Clear()` when
   `!Battle || !On` (`On` includes `!Classic`): bodies, pushers, floor released,
   `_onFieldMask`/`_cameInUpdate` reset. No path lets a held ragdoll leak into
   the next battle or the field. No double body at hand-back: the single
   override owns the root, the game's own KO pose is ignored while it is on,
   and the return blends from where the body lies (live, both legs below). Quit
   is process teardown; the DontDestroyOnLoad ragdoll world is in-process only.
2. **Two KO'd, aeon KO'd, Escape, Change.** Two KO'd is live-proven (lane
   run12-two PASS 9/9; my review-two leg: both bodies held through the aeon,
   second still lying held after the first's revive). Aeon-KO'd and
   Escape/Change remain rule-test-only, and the tests are honest about it only
   up to a point: they drive the director's sensed booleans (onField/aeonNow/
   cameIn), not raw game flags. The Change inference (any human mask rise
   within `ChangeSlack=8` updates while the body is off, unkept, no aeon) is not
   measured from a live Change in this lane, and neither is the Escape leg
   (though Escape ending the battle takes the Clear path). I did not add a live
   leg: scripting an aeon-losing fight and a Change-to-reserve against a KO'd
   member is not cheap with the existing self-test, so this stays a follow-up.
3. **Follow-ups 1 and 2.** Follow-up 2 (shared floor lowered by an actor with
   no formation slot) is a real bug class and is fixed here (see Fixes).
   Follow-up 1 (F7 back to Remastered while the aeon is out brings no body
   back) is **not** a one-line fix: `Clear()` destroys the bodies on F7 to
   Classic, and `Fall()` refuses a fighter whose root is inactive
   ("off the field for an aeon ... it falls once shown"), so on the way back
   there is no pose to fall from until the party returns. Fixing it needs the
   fall state (or a spawn-from-rest-pose) kept across the look switch. It
   stays a follow-up; the owner check below covers trying it.
4. **Cost.** Accepted as reported (main-thread work mean/p95/p99 7.064/10.188/
   11.467 ms after vs 7.104/10.778/11.958 before; GPU 4.252/5.163/6.010 vs
   4.269/5.264/6.137; ragdolls +0.008 ms/frame, +49 physics steps from bodies
   awake longer; GPU-others ~0.8-0.9% both). Code audit: the new director paths
   are stack-only (no per-frame allocation; `Debug.Log` only on a held change,
   and `Hold` starts Held=true so the common summon path logs nothing).
   `KoBodyDraw.Opacity` is one call per drawn override actor. My floor fix adds
   one XZ distance on a fall, not per frame.
5. **StateView3D.cs.** The change routes the opacity through
   `KoBodyDraw.Opacity(over.HoldOpaque, ...)`. When `HoldOpaque` is false this
   is exactly the old min(game, vfx, forced) chain. `HoldOpaque` is set true
   only by the director, only for a lying body (or its non-Pending/
   non-Following weapons) while held, and cleared on Rise/Unhold. Classic:
   `On` is false, no overrides are ever created, so nothing changes. Petrify:
   `Fall` is refused for petrified slots, so no override and no flag. Non-KO
   standing fighters have no BodyOverride at all. Party picker / reserve
   portraits: the reserve path continues before the opacity site, and picker
   figures carry no ragdoll override. One wart: StateView3D now references the
   Ragdolls namespace type; compile is clean, no cycle observed.
6. **Tests.** The lane's red/green progression in REPORT (7/17 fail on stubs,
   4/21 on the single-flag rule, 1/22 on the no-window test) is credible and
   the 23 tests do pin the rule: hold through the aeon and the gap after it,
   no time window, two bodies independent, changed-out not revived by a later
   summon, opacity rules, kick and splash rules. They do not pin F7 (no live
   or rule test for the look switch; F7-to-Classic going is live-only in run9)
   and, per item 2, they pin the director's booleans rather than the game's
   flags for Change/Escape/aeon-KO.

## Fix (review)

- **4894a14d2 lane(ko-body-stays): a fall outside the arena does not lower the
  shared floor.** Red test first:
  `ANewlyFallenBodyOutsideTheArenaDoesNotLowerTheSharedFloor` in
  KoBodyDrawTests (24th test). `RagdollDirector.ShouldLowerFloor(centre,
  radius, fallenPos, baseFloorY)` is true only when the faller is below the
  floor **and** within the arena radius on XZ; `EnsureWorld`'s lowering branch
  is gated on it. A faller outside the arena (no formation slot, at (0,0,0) on
  stage 9,1,0) still gets its own `FloorAt` floor from `Fall` and the floor
  box still recentres via the existing `outside` branch, but it no longer sets
  `_baseFloorY` to its height or calls `LowerFloor` on every lying body.
  In-arena lowering (the B345 behaviour pinned by existing RagdollTests) is
  unchanged: below + inside the arena still lowers.

## Checks (reviewer, on 4894a14d2)

- `tools/unity.sh check`: FFXU compile ok, exit 0.
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`: ok,
  selects `FFXU.Tests.KoBodyDrawTests` (24 tests). Final filter in
  `.scratch/ko-body-stays/filter.txt`:
  `KoBodyDraw|Ragdoll|AeonKo|StateView|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`
- `tools/unity.sh test EditMode "<filter>"`: 163 total, 163 passed, 0 failed,
  0 skipped, exit 0 (XML `.scratch/unity-EditMode.DxEj9mtC.xml`). The new floor
  test passes; pre-fix the class compiled against a missing method (red by
  construction) and the filtered run before the fix was 162/162.
- Player build: `tools/unity.sh build linux64` Succeeded (0 errors), synced
  from 4894a14d2. Native plug-in not rebuilt: NativeExportsTests is not in the
  filter and nothing native changed.
- Live, hidden on x-boss via tools/xleft.sh, developer save 12 only,
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ko-body-stays`:
  - One KO, stage 9,1,0, place -11.7,-90 (`review-one.log`): PASS 7/7.
    Summon gap: aeon first showed upd 2491, battler 0 still on. Opacity 7852
    frames, 0 hidden, 0 faded (game hid/faded the fighter on 4502). Kick
    20.8 u/s (6.9 up) at runner 59 u/s. Revive from where the body lay.
  - Two KOs, Omega 34,0,0, `--aeon-ko-body-two` (`review-two.log`): 8/9.
    Summon gap upd 1335, battlers 0 and 4 still on. Both bodies held, second
    still lying held after the first's revive; opacity 16026 frames, 0 hidden,
    0 faded. The one FAILED check is the kick: nearest run passed 19.9 units
    from the body (reach 10.9) and never came within reach that run, vs the
    lane's run12 kick at 105 u/s. Omega's floor is 0 and the fallers are inside
    the arena, so this is run geometry, not the floor fix; the kick path itself
    is proven live in review-one (20.8 u/s) and clip2 (20.9 u/s).
- Boxes cleaned at the end (`tools/xleft.sh --host x-boss clean`; the synced
  player was removed with the lane folder). Owner players PIDs 2496191 /
  1664712 untouched; no pgrep/pkill used; waits were on exact PIDs.

## Implementer quality (Opus high)

Well: the cause was measured, not guessed (summon gap settled from live logs
at upd 2464/1302/1372/2491/1335, all <= 0, instead of a time window); the rule
is a small pure function with honest red/green steps; the actor row is kept in
the snapshot (no repeat of the B502 Retain/Rebind error); the self-test mode
checks the real thing live (opacity per frame, kick, dismissal place, revive
place) and the `--ragdoll-aeon=before` switch gives a true red baseline; cost
is reported as work-minus-waits with the GPU-others line. The report is candid
about what is test-only.

Badly: the Change detection is an inference dressed as a rule — `cameIn` (any
mask rise within 8 updates) was never measured against a live Change, and the
tests encode the director's booleans, so "Change/Escape covered" reads stronger
than it is. The `HoldInView` change-log never fires in any live log I checked
(Held starts true and Kept turns on silently), so the one diagnostic that would
show the hold engaging is dead in practice. Follow-up 2 was left as a
test-stage artefact when it is a real shared-state bug class (fixed here).
The F7-back failure was left as a self-test FAIL with no owner-visible note
until this review's owner check.

## Follow-ups

1. F7 back to Remastered while the aeon is out: bodies do not come back until
   the party returns. Needs fall state kept across the look switch (or a
   spawn-from-rest-pose when the fighter is shown again). Owner check below.
2. Live legs for aeon-KO'd, Escape (battle-ending) and Change-to-reserve with
   a KO'd member: scripted fights the aeon loses / a Change while one member
   is KO'd, to measure the actual flags behind `onField`/`aeonNow`/`cameIn`
   and the 8-update ChangeSlack.
3. `HoldInView` transition log never fires (Held initialises true, Kept sets
   silently): either log on Kept/Replaced transitions or drop the log.
4. Per-body floors (the full form of follow-up 2): shared `_baseFloorY` still
   moves for in-arena falls; bodies outside the arena rely on `FloorAt`.
5. x-left runs need `--assume-focus` (lane follow-up 4); pre-merge USS flake
   (lane follow-up 5) did not recur.

## Owner check

In the build: get a member KO'd, summon an aeon (Valefor is fine), let it
land and hit, dismiss it, and revive the member with Phoenix Down. The KO'd
body should stay lying on the field the whole time — visible beside the boss
while the aeon fights, still there when the party fades back in, kicked if
Yuna or another runner passes through it — and the revive should get up from
exactly where it lies. Also try: with the aeon out and a member KO'd, press F7
to Classic (the bodies should go) and F7 back to Remastered while the aeon is
still out (known gap: the body does not come back until the party returns;
note whether that bothers you). And, if you get the chance, Change a KO'd
member out to a reserve and then summon: the changed-out body should stay
gone.

## Stills for the lead

No new still. The party-back stills (`.scratch/ko-body-stays/clip/
aeon-ko-body-6-dismissed.png`, `aeon-ko-body-7-party-back.png`) do not show
the body because it is outside the game camera's frame at those moments;
clip2.log ticks upd 3519/3531/3565 (rig present, override yes, matAlpha 1.000)
are the named proof, and `.scratch/ko-body-stays/review-frames/frame-38.jpg`
(and 41/44/47/50) show the camera never pans to it after the dismissal.
