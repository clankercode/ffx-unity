You are the independent reviewer (and fixer) for lane B555 cactuar-autosave in
/data/projects/ffx-unity-wt/cactuar-autosave (branch lane/cactuar-autosave, ready 1f6524bb5, head 5fc70e53f).
Work only in this worktree. Merge ffxu-dev first if it has moved, keeping both sides.

Read first:
- docs/lanes/RULES.md
- docs/lanes/briefs/B555-cactuar-autosave.md
- .scratch/cactuar-autosave/REPORT.md
- the diff: `git diff ffxu-dev...HEAD`. It touches:
  - Runtime/UI/AutosaveCactuarSprite.cs (new, ~800 lines; replaces B526's class in AutosaveChocobo.cs)
  - Runtime/UI/AutosaveChocobo.cs (old class removed)
  - Tests/EditMode/AutosaveChocoboTests.cs

Review hard, then fix what you find. Commit each fix, with a red test first where the fix is code.

1. **Against the brief.** The owner asked for a cactuar that (1) looks like one, (2) runs like one rather than like a
   crab, (3) has 90° elbows and knees, and (4) is cute and chibi. The art must be original: drawn in code, with nothing
   traced or copied from the game's files or renders. Check:
   - The indicator keeps the chocobo's rules:
     - the same window, fade and 15 fps clock;
     - the sheet is built once on a worker;
     - zero per-frame work or allocation;
     - it scales with the UI.
   - Only `bika*` rooms show the cactuar. Every other room still shows the chocobo.
   - The `Look` enum and `Shipped`: a swap really is one line. No dead looks are built at run time (only the shipped
     look's sheet is built).
   - A teardown or re-show leaks no texture (hideFlags, Destroy), on a room change and on quit.
   - The 800-line file: is the code that draws the shapes shared with the chocobo's painter where it could be, rather
     than copied? Don't refactor for its own sake. Flag a copy only if it would let the two painters drift apart.
2. **Pictures.** Look at:
   - `.scratch/cactuar-autosave/clip/stills/sprite-4x-cycle.png`;
   - `corner-strip.png`;
   - `full-090.png`;
   - `sprite-4x-fade.png`.

   Describe each in words. Check these points at the real on-screen size and at 4×:
   - the outline and the cel shading on the sand background;
   - the limbs reading as right angles;
   - no edge cut off at the cell border;
   - no mip bleeding between frames.
3. **Tests.**
   - Do the new tests fail on the old code? Revert the lane's commits in a scratch copy and name the tests that go red.
   - Do they call the real AutosaveCactuarSprite, not copies of it?
   - The ±90° joint test: does it measure the drawn pose, or only the pose numbers fed in?
4. **Checks.**
   - `tools/unity.sh check`.
   - `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`, starting from
     `AutosaveChocobo|Autosave|AllocationWindowsRuleTests|UiOrderTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard`
     (widen it if needed).
   - `tools/unity.sh test EditMode <filter>`. Write the final filter to .scratch/cactuar-autosave/filter.txt.
   - Live, if anything you fixed changes what is drawn: run on **x-left** first
     (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/review-cactuar-autosave tools/xleft.sh --host x-left ...`). Use the
     lane's `--selftest-autosave-chocobo=clip --devsave=82 --autosave-warp=137,0`, in Remastered this time (the lane
     ran Classic only). Use x-boss (hidden) only if x-left's slots are full.
   - PIDs 2496191, 1664712, 3191551 and 3437089 are the owner's players. Never touch them.
   - The choice-gallery server PID 4036530 (port 10495) must stay up. Never stop it.

Rules:
- Never push, never run tools/wt.sh land, and never edit the main tree (/data/projects/ffx-unity).
- Run players only through tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs.
- Never end your turn to wait for something: poll logs yourself (sleep, then tail) in the same turn.
- Use developer saves only, and never open ~/.config/unity3d/.
- Nothing from the game goes in git: `git diff --name-only ffxu-dev...HEAD` must list no picture, frame, clip or
  dump.
- Before each commit:
  1. restore any re-saved Settings/*.asset and ProjectSettings/*.asset, and run
     `git checkout -- unity/FFXUnity/Packages/`;
  2. git add;
  3. python3 -I tools/check-privacy.py;
  4. commit, with no attribution lines.
- Clean your run folders on both boxes at the end.

Finish by writing .scratch/cactuar-autosave/REVIEW.md:
- line 1: `land`, `land with follow-ups` or `do not land`;
- line 2: `reviewed head <sha>`;
- then:
  - findings;
  - fixes, with their commits;
  - checks, with numbers;
  - an "Implementer quality (Opus xhigh)" section;
  - follow-ups;
  - an owner-check paragraph (what the owner can try in a build);
  - the paths of any new stills.

Commit REVIEW.md last, with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head
sha and the filter you ran. Send it to "ffx-unity" with SendMessage, then stop.
