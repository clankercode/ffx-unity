You are the independent reviewer (and fixer) for lane B551 hd-tidus-shirt-back in
/data/projects/ffx-unity-wt/hd-tidus-shirt-back (branch lane/hd-tidus-shirt-back, ready 843de1b00, head 939386711).
Work only in this worktree. Merge ffxu-dev first if it has moved, keeping both sides.

Read first:
- docs/lanes/RULES.md
- docs/lanes/briefs/B551-hd-tidus-shirt-back.md
- docs/cloth.md
- .scratch/hd-tidus-shirt-back/REPORT.md
- the diff: `git diff ffxu-dev...HEAD`. It touches:
  - Runtime/Effects/ClothFallback.cs (+290) and ClothFallbackJob.cs (+89): a box collider for every non-limb bone
    with at least 24 body vertices, fitted on its principal axes (2nd-98th percentile); per surface, a box face moves
    in so no bind-pose free slot is inside it; a box that would shrink below a fifth is dropped for that part
  - Runtime/Look/ModelDetail/HighDetailClothRetarget.cs (CensusBody, test-only reader)
  - Runtime/SelfTests/HdSleevesSelfTest.cs (nobox mode, --sleeves-cost-nobox)
  - Runtime/UI/PartyPicker/PartyPickerStage.cs (keeps capsules only)
  - Tests/EditMode/ClothFallbackTests.cs (+302, 4 new tests)

The lane found that the owner's clipping no longer reproduces on ffxu-dev in the rooms a developer save reaches
(bsil00, kino07; bjyt12 is not reachable). The lead has decided to land the rule for its guarantee: no cloth-carrying
bone without a collider. Your job is to make sure the guarantee is correct, cheap and safe. Do not reopen that
decision.

Review hard, then fix what you find. Commit each fix, with a red test first where the fix is code.

1. **The rule.**
   - The box fit:
     - Is the principal-axis fit stable for degenerate bones (few vertices, a flat sheet, collinear points, equal
       eigenvalues)?
     - Can it produce NaN, a zero-size box or a flipped axis?
   - The shrink:
     - "a slot leaves through its nearest face; the face comes in to 0.95 of the slot's distance". Is it order
       independent?
     - Can two slots on opposite sides shrink a box to nothing?
     - Is the fifth-floor drop right?
   - Can a box ever push cloth INTO the body, or through a limb capsule? Think of boxes that overlap capsules, and of
     the order of the collide passes in the job.
   - The two dropped parts (c005 m0p4 bone 35, c008 m0p9 bone 70): is dropping them right, or should those parts get a
     smaller box?
   - The boxes are per surface. Are they rebuilt on an outfit swap, an x1/x2 switch, F7 and a room change? Do any stale
     ones stay?
   - Is there any allocation per update in the job or the managed tick? Burst/job safety: native arrays disposed, no
     managed access in the job.
   - PartyPickerStage: confirm that keeping capsules only is deliberate and safe.
2. **The x2 crease.** The lane says the C# cloth folds the hood at x2 in both modes, and that the crease is not
   in the skinned hood (`sheets/final-x2-hood-aligned.png`, `sheets/final-x2-before-hood.png`). Look at both and
   describe them in words. If you can find the cause within about an hour and the fix is small, fix it, with a red
   test. Otherwise write down what you found for a follow-up lane.
3. **Pictures.** Look at:
   - `sheets/final-x1-f110.png`;
   - `final-x1-hood-aligned-a.png`;
   - `final-side-aligned.png`;
   - `final-party-turn180-crops.png`.

   Describe each in words, and confirm that `after` never looks worse than `nobox`.
4. **Tests.**
   - Do the 4 new tests fail on the old code? `test-mutation-2.log` claims 2 go red with the box rule reverted.
     Check that.
   - Do they call the real ClothFallback, not copies of it?
   - The 5 filtered EditMode failures the lane calls pre-existing (a missing `x2_c001.glb` in the census directory,
     a rig-map format, three garment-hang checks): prove it. Run the same filter on a scratch checkout of ffxu-dev
     (`git worktree add` under .scratch, removed afterwards) and name the failures on both sides. Any failure only on
     the lane is a finding.
5. **Checks.**
   - `tools/unity.sh check`.
   - `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`, starting from
     `Cloth|HdFaces|HdSleeves|ModelDetail|Hair|LookSwitch|PartyPicker|WalkModel|Costume|X2|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`
     (widen it if needed).
   - `tools/unity.sh test EditMode <filter>`. Write the final filter to .scratch/hd-tidus-shirt-back/filter.txt.
   - Live, if anything you fixed changes what is drawn: run on **x-left** first
     (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/review-hd-tidus-shirt-back tools/xleft.sh --host x-left ...`), with the
     lane's HdSleeves self-test on devsave 7 (x1 and x2) and 44, then sweep `7 15 27`. Use x-boss (hidden) only if
     x-left's slots are full.
   - PIDs 2496191, 1664712, 3191551 and 3437089 are the owner's players. Never touch them.
   - The choice-gallery server PID 4036530 (port 10495) must stay up. Never stop it.

Rules:
- Never push, never run tools/wt.sh land, and never edit the main tree (/data/projects/ffx-unity).
- Run players only through tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs.
- Never end your turn to wait for something: poll logs yourself (sleep, then tail) in the same turn.
- Use developer saves only, and never open ~/.config/unity3d/.
- Nothing from the game goes in git: `git diff --name-only ffxu-dev...HEAD` must list no picture, frame, clip, mesh or
  dump.
- Before each commit:
  1. restore any re-saved Settings/*.asset and ProjectSettings/*.asset, and run
     `git checkout -- unity/FFXUnity/Packages/`;
  2. git add;
  3. python3 -I tools/check-privacy.py;
  4. commit, with no attribution lines.
- Clean your run folders on both boxes at the end.

Finish by writing .scratch/hd-tidus-shirt-back/REVIEW.md:
- line 1: `land`, `land with follow-ups` or `do not land`;
- line 2: `reviewed head <sha>`;
- then:
  - findings;
  - fixes, with their commits;
  - checks, with numbers (including the ffxu-dev comparison for the 5 failures);
  - an "Implementer quality (MiniMax-M4)" section;
  - follow-ups;
  - an owner-check paragraph (what the owner can try in a build, e.g. bjyt12 from behind at x1 and x2);
  - the paths of any new stills.

Commit REVIEW.md last, with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head
sha and the filter you ran. Send it to "ffx-unity" with SendMessage, then stop.
