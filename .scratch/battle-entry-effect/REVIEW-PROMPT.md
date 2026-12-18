You are the independent reviewer (and fixer) for lane B512 battle-entry-effect in
/data/projects/ffx-unity-wt/battle-entry-effect (branch lane/battle-entry-effect, fix 2801984b4, merge 748536946,
report b5b2d2dfb). Work only in this worktree. Merge ffxu-dev first if it moved, and keep both sides.

Read first: docs/lanes/RULES.md, the brief docs/lanes/briefs/B512-battle-entry-effect.md, and
.scratch/battle-entry-effect/REPORT.md. Diff: `git diff ffxu-dev...HEAD` (native/ffx-unity-core/src/entry.rs +
abi/entry.rs + game.rs hooks, ffx_unity_screen.h, FfxGame.Screen.cs, ScreenPasses/BattleEntry.cs, EntryPass.cs,
EntrySelfTest.cs, ScreenPassesRuntime.cs, ShatterPass.cs, Resources/FFXUBattleEntry.shader, BattleEntryTests.cs,
ScreenPasses/README.md). The game's own code to compare against is read-only under upstream/ffx-rust
(crates/ffx-glue-other/src/l8_vfx.rs opus_encount5_draw, ffx-vfx/src/opus.rs opus_encount5_make).

Lead's picture check (done; you can't read images): the Remastered sheets in
.scratch/battle-entry-effect/report/remastered/ are right after the fix. The streaks run from the screen middle to
the edges, the whole screen goes white from about 2.4 to 4.0 s, and the battle fades in through thin streaks at
4.3-4.7 s. The earlier inset white rectangle is gone (margins 0 in white-s2-*.txt).

Review hard, then fix what you find (commit each fix, red test first where it is code):
1. Faithfulness: does BattleEntry decode the game's records the way opus_encount5_make/draw use them (positions,
   the fade on the texture coordinate only, alphas fade_byte × near/128 and × far/128, kinds 1-3 only)? Any kind,
   count or field the decode trusts without a bound check (record count, NaN, out-of-range fade)?
2. Native hooks: entry.rs is 691 lines. Are the hooks read-only, main-thread only, reset on battle end, room change,
   load and quit? Any lock held across an engine call, any per-frame allocation, any state that outlives a battle?
   Does `--no-battle-entry` turn it fully off (no capture, no pass)?
3. EntryPass: the zoom blur "with a memory" stepped once per game update. Is it correct at ×2/×4 (stepped per game
   update, not per frame) and at ×0.5? Does the trail keep moving through a load stall while the lines hold (the
   lane's follow-up): is that wrong enough to fix here? RTs released on battle end, resolution change and quit; no
   leak over 20 battles; MSAA/OpenGL fallbacks; Classic and Remastered both drawn.
4. Interaction with ShatterPass and other screen passes (ScreenPassesRuntime order): can both run at once, and does
   the change to ShatterPass alter its look?
5. Cost: the lane measured GPU +0.26 ms mean while the effect plays. Is there any cost when no entry effect is
   running (idle field, ordinary battles)? It must be zero then.
6. Tests: do BattleEntryTests fail on the old code and pin the rule (line from middle to ring end, fade on texture
   coordinates only, dark/lengthless lines take no quad)? Native tests for the capture?
7. Checks: tools/native.sh clippy linux and test linux (entry tests); tools/unity.sh check;
   `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` starting from the brief's filter plus
   `|StaticTablesGuard` (widen it if it misses a changed test class), then tools/unity.sh test EditMode with it.
   Write the final filter to .scratch/battle-entry-effect/filter.txt. After any code fix: the lane's x-boss hidden
   probe (devsave 7, both looks) and the sweep `7 15 27`, with
   FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-entry-effect, developer saves only, plus one run at ×2 that reports
   the white stage's length in game updates. PID 2496191 / 1664712 are the owner's players; never touch them.

Rules:
- Never push, never run tools/wt.sh land, never edit the main tree.
- Run players only via tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs. Never end your
  turn to wait.
- Developer saves only; never open ~/.config/unity3d/.
- Nothing of the game goes in git: check `git diff --name-only ffxu-dev...HEAD` holds no picture, frame or dump.
- Before each commit: restore any re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/; git add;
  python3 -I tools/check-privacy.py; commit. No attribution lines.
- Clean both boxes at the end.

Finish with .scratch/battle-entry-effect/REVIEW.md:
- line 1 `land`, `land with follow-ups` or `do not land`;
- line 2 `reviewed head <sha>`;
- then findings, fixes (with commits), checks with numbers, an "Implementer quality (glm-5.4)" section (what the lane
  did well and badly), follow-ups, an owner-check paragraph (a story battle's start in both looks at ×1 and ×2: the
  swirl from the middle to the edges, full white, then the battle; no inset panel), and the paths of any new
  pictures for the lead.
Commit it last with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head sha and the
filter you ran. Send that to "ffx-unity", then stop.
