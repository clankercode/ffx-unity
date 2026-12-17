ready 068a51846
Lane B516 magic-urn-helper (DeepSeek-Flash trial), fix round after lead review. Worktree /data/projects/ffx-unity-wt/magic-urn-helper, branch lane/magic-urn-helper. Merged ffxu-dev (068a51846; 0 behind before ready).

Lead fixes (test-first, red shown in lane history 7f2c80331/281c64214/df8307b83)
1. pick == 0 badge: lowest living un-hit m255 copy in 21..24, not slot 21 only (Lua right_slot + native right_slot_pick; Lua test pick0 with 21 dead -> badge 22).
2. Already-hit urn is spent (second hit always Wrong!, m202 e3 l28 / m255 e3 l28): hit_mask (5-bit, slots 20..24) read live in API 46 record. pick != 0: slot 20 hit -> badge clears (reason in RULE.md + mod README: only the real urn pays the rare prize table, a copy is a strictly worse bet). pick == 0: badge moves to the next un-hit copy. Native rule test + Lua test (right urn hit -> no badge on it).
   Correction vs lead text: m202 hit latch is worker1 v4 = storage3+0x10 (e3 l27), NOT v3/+0xc (that is the pick-rolled latch); m255 v8 = storage3+0xc. Descriptor-proven (.bin var tables).
   Native resolution root cause (found via live mask staying 0): in battle ctrl VAR_ADDRESS = GetFieldPtrb8, so storage 3 = u32[w+0xb8]+off (AtelSetMyWorkAdrs private work); workers matched by battle-actor byte w+0xc0 (MsAtelChrInit stamps 20..27), not BIND_PC/CHR_TOP. Fake rebuilt to the real battle layout: red (got 0, want 5) -> green.

Gates on merged tree (068a51846, REPORT commits after)
- Native clippy clean; tools/native.sh test linux magic_urn 5/5; build linux + install-unity linux ok.
- tools/unity.sh check ok; check-test-filter ok (same union filter selects all 5 touched classes); EditMode union 385/385 passed, 0 failed (.scratch/unity-EditMode.ZuwBtPtw.xml; RealDataIsolation teardown inconclusive from the owner's live player writing settings.json mid-run — external, 0 test failures).

Live (x-boss hidden, devsave 7, --mute, enabled shadow copy of the mod, urn-hit harness)
- --battle=63,0,6 (nagi05_06) --selftest-battle-info=urn-hit --urn-hit-attack: log ".scratch/xleft/20261217-201854-1858635.log": pick 4, badge20=True, shot urn-hit-before; Attack landed -> "urn-hit landed target=20 mask=17"; mod log "pick 4 hit_mask 17: no right urn"; after: onTarget=False onTrap=False; PASS urn-hit PASS (target=20 pick=4 mask=0x11 cleared/moved). Pre-hit mask 16 (slot 24 latch already set by the game's own rolls) -> 17 after the hit on slot 20, so the live latch read works end to end.
- Pictures (never opened, for lead): .scratch/magic-urn-helper/shots/urn-hit-before.png, urn-hit-after.png. Evrae silence from pass 1 stands (hiku15_00 excluded by scene).
- Not verified by me: pixel placement in the new shots (badge state proven by log + harness flags).

Follow-ups
- API 46 taken by this lane (unchanged this round beyond hit_mask in its record).
- Run folders cleaned on x-boss and x-left (clean --all) after this report.
- DeepSeek trial note: first-pass harness needed 2 live iterations; fix-round native fake initially encoded wrong latch addressing (VAR_ADDRESS early-return + BIND_PC matching) — caught by red test + upstream chain, fixed descriptor-verified. Honest cost: several long diagnostic rounds on the latch resolution before the live proof.
