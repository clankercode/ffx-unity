ready 8ca6a538d
Lane B516 magic-urn-helper (DeepSeek-Flash trial). Worktree /data/projects/ffx-unity-wt/magic-urn-helper, branch lane/magic-urn-helper. Merged ffxu-dev (53579dbb3; rechecked 0 behind before ready).

Changed
- Rule (game scripts, .scratch/magic-urn-helper/RULE.md + mod README): formations nagi05_06 (scene 0x01AE0006) and nagi05_50 (0x01AE0032) field m202 at slot 20 and m255 copies at 21..24. All battle ctrl works share storage 1 (ATEL_WORKS 0x01134570): pick at +0x24, outcome at +0x28. m202 e2 rolls pick=Random16()%5 once per battle; trap slot = 20+pick (m255 e3 compares pick to slot-20, m202 e3 checks pick==0). Right urn: slot 20 unless pick==0, then slot 21. Pick outside 0..4 or no living urn at the chosen slot: nothing (never guess). Live log lines name scene/pick/trap/real/right/outcome.
- Native API 46 (needed; 43-45 taken): native/ffx-unity-core/src/magic_urn.rs + abi/magic_urn.rs read the shared pick/outcome live, gated to the two urn scenes in battle; documented in docs/modding.md (API version 46, CurrentApi 42->46). C# interop FfxGame.MagicUrn, ModState fields, ModHost magic_urn table+event (PushState46), ModRuntime change event. No writes to the game.
- Bundled cheat mod unity/FFXUnity/Assets/StreamingAssets/mods/magic-urn-helper/ (api 46, enabled=false, cheats=true): event-driven only (magic_urn/battle_start/enemies_changed/battle_end/room_enter; no update/frame handlers), gold RIGHT badge via shared ffxu.badges row (anchors to drawn head, smooth at any speed), cleared on battle end. README carries the rule section.
- Follow-up fix from the live check (8ca6a538d): the Lua gated on battler `targetable`, which is aim-only (false until a target pick opens; no enemies_changed then), so the marker never showed live. It now gates on living m202/m255 enemies in the native-gated scenes (Evrae's never-aimable m255 is in hiku15_00, still excluded by scene). Doc comments in ModState.cs and docs/modding.md clarified; tests updated to assert marking with targetable=false.

Tests (red step shown)
- Native red first: stub right_slot/read -> 2 FAILED (exit 101). Green: clippy clean after #[allow(dead_code)] on right_slot (dead_code red first); tools/native.sh test linux core 960 passed / 0 failed / 2 ignored (3 magic_urn tests); build linux + install-unity linux ok.
- EditMode red first: CS1061/CS0117 (missing ModState.MagicUrn*/ModEvent.MagicUrn). Green: Modding filter 305/305 passed (after CurrentApi 42->46 bumps in 4 test files).
- Final union on committed tree: tools/unity.sh check ok; check-test-filter ok (expanded filter "...|UiOrderTests|AbilitiesUnlearn|CaptureFloat" — the brief filter missed the two CurrentApi-bump classes, STEP FAIL shown then fixed); EditMode union 385/385 passed, 0 failed, 0 skipped (.scratch/unity-EditMode.fW9budJ2.xml). No flake rerun needed.

Live (x-boss hidden, devsave 7, --mute, enabled shadow copy of the mod via --mods-dir, BattleInfo not-target harness)
- Urn battle --battle=63,0,6 (nagi05_06): first run exposed the targetable bug (pick read live 0->4, "no right urn" twice). After the fix: "[mod magic-urn-helper] magic-urn-helper: scene 28180486 pick 0 trap slot 20 real slot 20 right slot 21 outcome 100" then "pick 2 trap slot 22 real slot 20 right slot 20 outcome 100" — marker set and moved on pick change. Pictures (never opened, for lead): .scratch/magic-urn-helper/shots/urn-not-target-remastered.png, urn-not-target-classic.png.
- Evrae --battle=52,0,0 (hiku15_00): battlers #20(m119) #21(m149 not-target) #22(m255 not-target); zero "magic-urn-helper:" lines (grep count 0 vs 2 in the urn run) — no marker. Pictures: .scratch/magic-urn-helper/shots/evrae-not-target-remastered.png, evrae-not-target-classic.png.
- Not verified by me (no image reading): the badge's on-screen placement/legibility in those PNGs — lead to look. Badge registration is proven by the log line + EditMode badge assertions, not by pixel counts (pale-gold pixel counts were inconclusive and background-dominated).

Follow-ups
- API 46 is now taken by this lane; lanes on 43-45 should rebase their numbers.
- `targetable` semantics (aim-only) may surprise other mods; docs now state it plainly.
- Run folders cleaned on x-boss and x-left (clean --all) after this report.
