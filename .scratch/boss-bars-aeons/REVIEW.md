land with follow-ups at eea46e051 (lane head before this file's own commit; ffxu-dev merged at 9586cbd59)

# Review of lane B429 boss-bars-aeons (review-and-fix, glm-5.4 high)

Worktree `boss-bars-aeons`, branch `lane/boss-bars-aeons`. The lane head was 9fcca0222; ffxu-dev (51cfa2c39) is
merged under it with both sides kept and no conflicts. Everything below was run in that worktree.

## Verdict

Land. The lane's five commits do what the report says, and the two claims I could test against the game's own files
(the Cinzel widths, the two stripped shaders) hold. I found one real behaviour bug and two smaller ones, all fixed
here with tests, and a list of things that were not and could not be verified, which are the follow-ups.

## Findings, by the prompt's five checks

1. **Gauges in summons.**
   - Bug (fixed, 1f5e85e7d): the held gauge was keyed by slot only. A wave or a replacement monster in the same slot
     inherited the last one's shown gauge and its charge. The model now records the monster (`mid`) and drops the
     slot's gauge when another monster takes it; the new one waits for the game's own limit bar.
   - Bug (fixed, same commit): an open gauge stayed drawn for a dead owner during the 1.5 s kill hold. The lead's bar
     and the peers' bars now follow the rule the co-boss plate already had (`HasOd && !Dead`). The band and the rows
     keep their room, so nothing jumps when the gauge goes.
   - Death: the gauge is not drawn (above). The record itself lives until the next `battle_start` clears `od_held`
     (model.lua 77 and 105), which is harmless because nothing reads it once the band has faded.
   - Leaving battle: the band holds 1.5 s and fades; the records are cleared at the next `battle_start`.
   - Party swap: touches party slots only; enemy slots are not rewritten.
   - Aeon dismissal: the game's flag returns; `od_shown` is true again and nothing changes.
   - An actor that never had a gauge: `shown` needs the game's own `limit_bar` once, and now also the same monster.
   - `raw_limit`: main.lua 1041-1043 reads `raw_limit`, `raw_limit_max` and `limit_bar` from every enemy.
     They are pushed on the same battler tables as `ffxu.state.battlers` (ModHost.Api15.cs), so an enemy entry and its
     battler agree. `mod.toml` asks for `api = 15`, so an older host refuses the mod instead of feeding it nils.
   - The enemy Overdrive windows of the native HUD and the encounters mod still hide under two summon magics and when
     dead (`EnemyLimitRules.ShouldShow`, the game's `MsGetChrLimitBarFlag`). That is game-faithful and not this lane.
2. **Glass class.**
   - `HudGlassBackdrop.BlurFor(menu)` copies the menu's blur settings with `Opaque = true`. `MaskedBlur.Compute` then
     writes 1 into `_MbDither.z` for the HUD target, the composite returns alpha 1 there, and the glass mesh multiplies
     the texel alpha by its tint alpha, which is what was producing the discs and holes.
   - Every HUD user samples that one target: bar and plate tracks of kind Glass and TintedGlass (ModHudView.cs, the
     bar drawer and the co-boss plate) through `AddGlassPoly`. No other file reads `HudGlassBackdrop.Texture`.
   - The menu and map blur (`MaskedBlurPass`, in place) keeps its own settings object, so it is unchanged by
     construction. The lane's tests pin `_MbDither.z` and the shader line, and `MaskedBlur` is in the filter below.
   - I found no other consumer of the blurred frame's alpha.
3. **Names.**
   - How the advances were measured: they are the font's own `hmtx` values, rounded to 2 decimals. I parsed the bundled
     `Cinzel-Bold.ttf` with a stdlib Python reader (`.scratch/boss-bars-aeons/review/ttfadv.py`): the largest
     difference is 0.005 em. Lowercase is 0.92 of the caps. Kerning is ignored, so a pair such as AV is over-estimated
     a little, which errs toward squeezing. Digits range 0.39 to 0.65 em where the generic table says 0.56.
   - Cached and allocation: the upper-case string sits in `PlateState.CachedUpper`, the fit's HP string in
     `CachedFitMaxStr`; `FollowFullWidth` recomputes a width from cached strings each layout frame. The name path
     allocates nothing after its first frame as far as the code goes; I did not add an allocation test for plates
     (the lane's zero-allocation test covers bars).
   - Bug (fixed, 0a6c83c13): `HudNameFit.Fit` let a NaN width or room through as NaN scales, because `<=` is false for
     NaN. A width that is not a number is no longer squeezed; a room that is not a positive number is no room.
   - Test boundaries: the lane's picture test ran at 720p only, and its widening test used `Squeeze`, which no drawer
     calls. Now: `Fit`'s boundaries (fits, exactly, empty, just too wide, at the floor, past the floor, 100 to 1e9 px
     names, rooms 80 to 0, negative and NaN); the plate drawers at 720, 810 (UI 75 %), 1080 and 1620 px (UI 150 %)
     canvases with a short, an empty and a very long name on ink, tile and co-boss plates; the widening through `Fit`
     at the same four scales.
   - What the tests say (measured: name px in room px, scale wide x high). At 720p Black Element 94.3 in 87.6,
     0.929 x 1; Sinspawn Gragagas 127.3 in 92.8, 0.729; Greater Sandworm 122.8 in 94.0, 0.765; Sinspawn Echuilles
     151.9 in 174.3, fits. A 30-character name on an ink plate: 0.41 x 0.68 at 720p, 0.48 x 0.81 at 1080p and at
     UI 150 %; on a tile plate 0.46 x 0.76 at 720p; on a co-boss plate 0.67 to 0.68 wide at all four scales. An empty
     name draws no label and the HP number still does.
   - Cleanup (fixed, 9eb59ef80): a dead local in `DrawInkPlate`.
4. **Anchors.**
   - 4 s envelope (`EnvelopeWindow`, 96 samples at 4/72 s), drift at most 0.3 heights a second, a real rise or fall
     followed at once. Snaps on identity change, a game-time jump back or over a second, a body jump over twice the
     height, and `snap`; the caller resets a battler that goes off screen and guards non-finite input; `StepWorld`
     returns the raw head for a non-finite one.
   - The lane's census covers 4 motion classes at x1, x2 and x4 and the B402 tests cover identity and snap.
   - Gap (closed by a test, 40ac7ee75): nothing held one speed and changed it mid-stream, which the game does (F2/F3).
     The new test changes x1/x2/x4 every 0.25, 0.5, 1 and 3 s for all four classes: the anchor stays finite, does not
     step more at a change than 1.5 times its class's steady worst, and keeps its envelope back at x1. It passes.
     Measured: the irregular class is the mover (0.11 to 0.13 units a frame right at a change, 0.09 to 0.26 between
     changes, settled range at most 1.17); slow orbit at most 0.03; fast bob and amorphous heave do not move the
     anchor at all.
5. **Watermark.**
   - Other users of `style.filter`: none. It is the only one in FFXU; the `filter:` hit in `pc-menu.uss` is a class
     name. So there was no class to fix beyond the one element.
   - Is always-included the narrowest fix: yes, as far as anything can prove. Both shaders are looked up by name at
     run time (`FilterFunction(FilterFunctionType.Blur)`), no material references them, so the build stripped them.
     Two entries in `m_AlwaysIncludedShaders` is the smallest change that keeps them. The lane's live run showed the
     blur working in a player after it; mine ran clean too.
   - Does `UiFilterShadersTests` fail on the old settings: by construction, yes. It reads `GraphicsSettings.asset` and
     demands both `{fileID, guid}` entries. I did not run it against the old settings (not run).
   - Cost per frame: an estimate, not a measurement. While shown, one target of roughly 520 x 106 px, two separable
     blur passes and a composite: well under 0.05 ms of GPU, a few draw calls and a target switch on the CPU. While
     none shows, no rendered element carries a filter, so the cost is zero. The summon bench below ran at 194 fps mean
     on x-boss with the HUD blur path live, which is not a measurement of the watermark alone.

## Fixes (one commit each, all on the lane branch)

- 1f5e85e7d a gauge belongs to its monster, not its slot (model.lua, main.lua; test
  `AnotherMonsterInASlotWaitsForItsOwnBarAndADeadOwnersGaugeIsNotDrawn`).
- 0a6c83c13 `HudNameFit.Fit` NaN guard; name tests at four UI scales; `Fit` boundary test.
- 9eb59ef80 dead local removed in `DrawInkPlate`.
- 40ac7ee75 `AnchorHoldsItsEnvelopeAcrossSpeedChangesMidStream` in OverheadBadgeTests.
- 89601819f and eea46e051 correct my own new name test (below).

## Checks

- `git merge ffxu-dev`: clean, 9586cbd59.
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode` with the prompt's filter plus `OverheadBadge` (the fixture the new anchor test is in):
  - on eea46e051: **220 total, 220 passed, 0 failed, 0 skipped** (`.scratch/unity-EditMode.8Md85MIH.xml`).
  - The lane's report says 2479 total for its filter. The prompt's filter as I ran it selects 220. I did not find
    which filter gives 2479; the lead's post-land union run covers the rest.
  - Two earlier runs failed on one test each, both my own: 40ac7ee75 (my version of the lane's 720p name test guessed
    that its four names fit; three of the four squeeze at 720p) and 89601819f (my mirrored co-boss plate passed
    `2,000` where the drawer measures against the drawn ` / 2,000`). Both are fixed in the two commits above.
- `tools/unity.sh build linux64` from eea46e051: `FFXU build linux64: Succeeded (0 errors)` (Mono).
- Live, hidden on x-boss through `tools/xleft.sh --host x-boss`, Vulkan, 1280x720, `FFXU_LOG_SCAN=fail`, developer
  saves only, the lane's flags, player eea46e051:
  - devsave 100 `--battle=72,0,0`, stamp 20261217-070210-3625571: 75 s, ended by its own timeout (rc 124; the
    player's quit line says its exit code reads 0). Log scan: ok, 0 exception or error lines.
  - devsave 110 `--battle=84,0,7 --bench=summon`, stamp 20261217-070332-3740054: rc 0, `ffx bench: PASS (194.4 fps,
    p99 7.93 ms; work 5.05/7.19/8.21 ms, render 2.06/2.46/2.71, gpu 1.68/2.17/2.26 mean/p95/p99; 667 draws, 1.0 KB
    GC a frame)`. Log scan: ok, 0 exception or error lines. x-boss numbers are not for comparing with x-left.
  - These runs show the HUD still draws with the gauge change in and no exception; the change itself (a dead owner's
    gauge, a replacement in a slot) needs a kill or a wave, which no-input runs don't reach. That part is EditMode only.
  - Run folder removed afterwards: `clean --all` took `/data/shared/ffxu-runs/review-boss-bars-aeons` (379M).

## Stills (`.scratch/boss-bars-aeons/review/stills/`, 11 pictures, 1280x720)

Taken from outside the player by its PID. I do not read images, so each line says what it should show and the numbers
I could take from it (mean brightness, share of black pixels).

- `100-t18` to `100-t56` (six, devsave 100, battle 72): Yunalesca's battle from its start, the party waiting at the
  command menu. The boss band at the top with her name, HP bar and numbers, the glass behind it showing the scene
  blurred with no bright discs or dark holes. No overdrive gauge unless the game shows her limit bar (the band is 104
  high, 112 with a gauge). All six: mean 34.8 to 35.7 of 255, 2 % black: a dark battle scene, not a black frame; the means
  barely move over 38 s, as a waiting battle should.
- `110-t14` (mean 185, 0 % black): the bench's start, a bright load or fade frame.
- `110-t20` (mean 159): the battle fading in.
- `110-t26` (mean 17, 35 % black): the summon entry, a dark cutscene frame.
- `110-t32` (mean 62) and `110-t38` (mean 43): the Magus Sisters fight after the summon, the sisters' rows in the
  peers layout with their Overdrive tracks under the bars.

## Follow-ups (none blocks landing)

1. The watermark's box is sized to the word. The ring copies sit 7.5 px out and the shadow is 0.22 em, so the glow
   may be trimmed faintly at the box edge. I could not measure it on the lane's still (the glow is faint and lies over
   the crimson blade). If the owner sees a cut edge, grow the box by the outer ring and the shadow.
2. First use of the blur compiles the two shaders (a possible hitch the first time FINAL FORM shows). Warm them at
   boot, or list them as preloaded shaders.
3. The watermark's cost while shown is estimated, not measured alone. Measure with a frame-timing probe if wanted.
4. The Cinzel table is right for the bundled font but nothing pins it. A test that reads the TTF's `hmtx` would catch
   a font swap.
5. A very long name gets narrow: 0.41 wide and 0.68 high on an ink plate at 720p. Legible or not is the owner's call.
6. `--bench=summon` on devsave 110 never reaches Yuna's own summon (the lane's note). A charged gauge during a real
   summon and Delta Attack are EditMode only.
7. The native and encounters enemy Overdrive windows still follow the game's flag (hidden under summon magics, when
   dead). If the owner wants those to stay up like the bars do, that is a new lane.
8. No allocation test for the plate name path (the bar path has one).
9. The filter totals do not match between the lane's report (2479) and the prompt's filter as run here (220).

## Owner check

B429 boss-bars-aeons is in the next build (lane 9fcca0222 with the review's fixes to eea46e051). Please look at:
- dome06 Yunalesca: the FINAL FORM behind her is a soft glow you can barely read, and its glow is not cut off at an
  edge.
- Magus Sisters during the summon, their attacks and Delta Attack: the sisters' OD gauges stay under their bars, and
  the glass behind bars and plates shows the scene blurred with no bright discs or dark holes.
- omeg00 (Black Element) and any fiend with a long name: no "..." on its plate; the name squeezes instead.
- A floating fiend (Dark Flan, Black Element) at x1 and x4: its bar no longer slides with the swing.
- A boss that dies: its OD gauge goes with it while the band holds its place; a replacement monster in the same slot
  shows no gauge until the game shows its own.
