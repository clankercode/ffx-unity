You are the independent reviewer (and fixer) for lane B519 ko-body-stays in
/data/projects/ffx-unity-wt/ko-body-stays (branch lane/ko-body-stays, ready ae0b6b628, report e23fe6953).
Work only in this worktree. Merge ffxu-dev first if it moved, and keep both sides.

Read first: docs/lanes/RULES.md, the brief docs/lanes/briefs/B519-ko-body-stays.md, and
.scratch/ko-body-stays/REPORT.md. Diff: `git diff ffxu-dev...HEAD` (Ragdolls/KoBodyDraw.cs, RagdollBody.cs,
RagdollDirector.cs, Ragdolls/README.md, StateView3D.cs, AeonKoSelfTest.cs, KoBodyDrawTests.cs, docs/dev-tools.md).

Lead's picture check (.scratch/ko-body-stays/clip/, 1862x1024, Sinspawn Echuilles underwater, Tidus KO'd):
- 1-ko and 4-aeon-landed: right. Tidus's KO body floats beside the boss, also while Valefor is out.
- 6-dismissed and 7-party-back: Tidus is still at 0 HP, but I cannot see his body anywhere in either frame; only
  Wakka (and Yuna in 7) stand there. 8-revived shows Tidus back at 260 HP. Settle whether the body is in the frame
  (behind the boss? off-screen?) or gone in the hand-back from the aeon to the party. The brief's point is that the
  KO'd body stays the whole time until a revive: if it goes or blinks at the hand-back, fix it. Use the lane's numeric
  checks (body position, drawn/hidden per frame, from the summon to the revive) and say which frames prove it.
  Take a new still of the party-back moment with the body in view if you can (camera permitting), and name it.

Review hard, then fix what you find (commit each fix, red test first where it is code):
1. Lifecycle: the hold has no time window. What ends it: revive, battle end, escape, F7 to Classic, a room change,
   a load, quit? Can a body leak past the battle (a held ragdoll left in the next battle or field)? Can the hold fight
   the game's own KO pose when the game draws the fighter again (double body, pop, the fighter hidden twice)?
2. Two KO'd members and one revived: the second stays down (run12 says so). Aeon KO'd, Escape and Change are covered
   by rule tests only: are those tests honest about what the game does (which flags, which states)? If a live leg is
   cheap with developer saves, add it.
3. Follow-up 1 (F7 back to Remastered while the aeon is out brings no body back) and follow-up 2 (the shared floor
   lowered by an actor with no formation slot): is either a one-line fix that belongs here? Follow-up 2 sounds like a
   real bug class (one body's fall moving the floor for every body): fix it if it is small, else say why not.
4. Cost: the lane's numbers say flat (main 7.06 vs 7.10 ms, GPU 4.25 vs 4.27). Nothing new per frame beyond the held
   bodies; no allocations per frame (check KoBodyDraw and the director's new paths).
5. StateView3D.cs change: what does it gate, and can it hide a fighter it should not (classic look, non-KO states,
   petrify, the party picker)?
6. Tests: do KoBodyDrawTests fail on the old code and pin the rule (hold until revive, two KOs, aeon in/out, F7)?
7. Checks: tools/unity.sh check; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` starting from
   `KoBodyDraw|Ragdoll|AeonKo|StateView|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`
   (widen it if it misses a changed test class), then tools/unity.sh test EditMode with it. Write the final filter to
   .scratch/ko-body-stays/filter.txt. If the installed native plug-in is stale (NativeExportsTests), rebuild and
   install it in this worktree first (tools/native.sh). After any code fix: hidden x-boss runs of the lane's aeon-KO
   self-test legs (one KO on 9,1,0; two KOs on Omega 34,0,0) as REPORT describes, with
   FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ko-body-stays, developer saves only. PID 2496191 / 1664712 are the owner's
   players; never touch them.

Rules:
- Never push, never run tools/wt.sh land, never edit the main tree.
- Run players only via tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs. Never end your
  turn to wait.
- Developer saves only; never open ~/.config/unity3d/.
- Before each commit: restore any re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/; git add;
  python3 -I tools/check-privacy.py; commit. No attribution lines.
- Clean the boxes at the end.

Finish with .scratch/ko-body-stays/REVIEW.md:
- line 1 `land`, `land with follow-ups` or `do not land`;
- line 2 `reviewed head <sha>`;
- then findings, fixes (with commits), checks with numbers, an "Implementer quality (Opus high)" section (what the
  lane did well and badly), follow-ups, an owner-check paragraph (what the owner should try in the build: a member
  KO'd, summon an aeon, dismiss it, revive; F7 while the aeon is out), and the path of any new still for the lead.
Commit it last with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head sha, the
filter you ran and any still's path. Then stop.
