review battle-visuals-2: land with follow-ups
7e11a7a1

# B181 battle-visuals-2: independent review (Opus, high)

Reviewed `git diff ffxu-dev...HEAD` (lane ready a1772e06), after merging ffxu-dev (1f4eb519: B183 minimap-2,
B172 anim-clip-overrides, B177 minigames-1x-3; no conflicts) and rebuilding native.

## Findings and fixes

1. **Owner report 2026-12-09 23:30 (Mi'ihen, build 104): enemy aeon's pyreflies too early, body vanished.** Fixed in
   7e11a7a1.
   - Cause, from the owner's log:
     - Valefor's magic 603 KOs Belgemine's aeon (slot 3, model m284, AI death pattern 1, no `op_et_eff` part).
     - B160's native boss fallback (`fxevents.rs::observe_boss_deaths`) pushes a death 6 updates later, while 603
       still plays.
     - `RemasterRuntime.Tick` fired the PyreSmoke burst at once and `FadeActor(slot 3, 16 updates)`
       (`ffx actor fade: slot 3 starts at update 813701`).
     - Only then did the game start magic 161, its own aeon departure dissolve, drawn through the VFX pass.
     - By then the forced fade had reached 0, and `forced == 0 → shown = false` hid the body under the game's
       dissolve.
     - The lane's Valefor case (our aeon KO'd, magic 279) never takes this path: party deaths are not fiend deaths.
   - Fix (the class: any fallback death of an actor the game hands to its VFX renderer):
     - `RemasterRuntime.cs:104-125` holds a fallback death (`IsFallbackDeath`: Death, D == 0, slot known, one
       PyreSmoke takes).
     - `Release` (`RemasterRuntime.cs:161-167`) frees it at the game's own end of the body:
       - VFX-drawn: `Fire`, the pyreflies only; the game's alpha is the fade.
       - No longer drawn, battle-camera hides excepted: `FireAndFade`, our 16-update fade as before, so Geneaux is
         unchanged.
       - At most `FallbackHoldCap` = 150 updates.
       - Dropped on an update going back (a load).
     - `StateView3D.cs:1731-1733` (`forced`) + `YieldToGame` (`StateView3D.cs:3028`): a forced death fade never applies to a
       VFX-drawn body.
     - Classic is unchanged: fallback deaths only reach Tick when a replacement took them.
   - Test: `Tests/EditMode/AeonKoDeathTimingTests.cs`, 6 tests:
     - hold while the killing spell draws the body (60 updates)
     - the dissolve fires without our fade
     - a dropped body fires with our fade
     - the cap and the drop
     - the fade yields to a VFX-drawn body
     - what counts as a fallback death
2. **Native safety of `vfx_actors.rs`: OK.**
   - Reads only, through `arena.is_mapped` before every read.
   - Slots bounded by `MAX_SLOTS` 256; pending bounded by `MAX_PENDING` 64.
   - No `unwrap`/`panic` on FFI paths: hooks use `first().copied().unwrap_or`, and the mutex is poison-safe.
   - The ABI goes through `with_game`.
   - Buffers are reused, with no allocation after warm-up: kept ring of 4 `Vec`s, `g.vfx_actors`.
   - The record layout matches the header, Rust and C#: `VFXA`, u32 update, u32 count, then {u16 slot, u16 flags,
     f32 alpha}; EditMode `BattleVfxActorDrawsTests` decodes it.
   - The ring resets when updates go back (load).
   - `nm -D` shows `ffxu_vfx_actor_draws`.
3. **The fade: OK, with the fix above.**
   - Valefor KO live in both looks:
     - no body after the dissolve
     - `hiddenFrames=10` are after the game ends it
     - no double draw: the game's VFX pass draws nothing of the body in Unity
     - Opacity lerps prev→cur by the frame blend, so it is smooth at any speed
   - ×2/×4 were not run separately (see follow-ups).
4. **Outline warp: OK.**
   - Passes 5/6 use `ClassicScreenEffects`' clip-space transform and its OpenGL UV flip.
   - Zero extra passes when `Distortion.Visible` is false.
   - IDs are point-sampled.
5. **Pyrefly counts: OK.**
   - `CountForRadius` is named and documented (dozen up to `CountRadius`, `FliesPerRadius` beyond, capped at
     `MaxFlies`).
   - Bulk centre/radius come from `BodySampler`.
   - Zero allocation.
   - Nit: `SmokeWidthScale` hardcodes `12f` (the dozen) instead of `Flies`.
6. **Paint order: OK.**
   - One rule in `UiOrder`: `PlaceUnderGameUi` before `battle-results-backdrop`/`ui-safe`, and
     `PlaceUnderBattleModal` before `battle-scan-safe`.
   - Pause, bug report, name entry, toasts and results stay in the front tier above Scan.
   - Mod windows stay clickable (`ModWindowsTests` pass).
7. **IL2CPP-safe: OK.** No reflection or `dynamic`; C# 9.

## Checks

- Native:
  - `tools/native.sh clippy`: exit 0.
  - Native tests: 438 passed, 0 failed, 3 ignored.
  - Build + `install-unity`: exit 0; `nm -D` shows `ffxu_vfx_actor_draws`.
- `tools/unity.sh check`: compile ok (after the merge, and again on 7e11a7a1).
- `tools/unity.sh test EditMode "Underwater|PyreSmoke|UiOrder|BattleVfx|AeonKo|Sensor|TargetOutline|ModWindows"`:
  140/140 before the fix, **146/146** after it (+6 `AeonKoDeathTimingTests`).
- AeonKoSelfTest on x-boss, player 7e11a7a1, devsave 12, `--battle=18,2,1`, `--language=en --assume-focus`:
  - Remastered: **PASS**, dissolveFrames=380, visibleDuringDissolve=370, fadedFrames=133, hiddenFrames=10.
  - Classic: **PASS**, dissolveFrames=383, visibleDuringDissolve=373, fadedFrames=132, hiddenFrames=10.
  - Log scan clean.
- Enemy-aeon case, live: not reproducible by a developer run.
  - Belgemine's battle script sets her aeon's HP (3000).
  - The enemy editor's file mod lowers Belgemine to 1 HP but not the aeon.
  - No HP-write hook exists, and the party at devsave 12 can't kill a 3000-HP aeon inside the self-test's 230 s.
  - So the cause is shown from the owner's log, and the fix is covered by the EditMode rules.
  - My enemy mode for the self-test (`--aeon-ko-enemy`) is kept out of the branch, as
    `.scratch/battle-visuals-2/review/enemy-mode-attempt.diff`.
- `tools/xleft.sh sweep 7 15 27` (x-left, 7e11a7a1): **3/3 PASS**.
  - Exact map/update matches 3/3.
  - Mean RGB difference: 7: 9.278, 15: 6.897, 27: 6.666 (lane: 9.17 / 6.897 / 6.666).

## Owner check

B181 battle-visuals-2: in a battle underwater, target outlines sit on the bodies as they wobble. A small fiend
releases a few pyreflies, a big one many, from its body. The Scan window covers mod windows, and pause, the bug
report and toasts cover Scan. When your aeon is KO'd it dissolves smoothly. **When you beat Belgemine's aeon (Mi'ihen
or later), the body stays through the game's own departure dissolve and the pyreflies start with that dissolve, not
during your attack.** Both looks.

## Follow-ups

- Live enemy-aeon kill: needs a way to set an enemy's HP in a developer run, such as a native HP-write test hook or a
  devsave just before Belgemine's aeon falls. Then add the enemy mode to `AeonKoSelfTest` (draft in the diff above).
- `AeonKoSelfTest` depends on the game text language. A fresh data dir is Japanese, so `Row("Summon")` stalls unless
  `--language=en` is passed. Match by kernel id instead.
- Smoothness of the aeon dissolve at ×2/×4 and a 20-battle leak run were not measured separately.
- Nit: `PyreSmoke.SmokeWidthScale` hardcodes 12f; use `Flies`.
- Magic 279's opaque white quads (lane REPORT) are still open.
