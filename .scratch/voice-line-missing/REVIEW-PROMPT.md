You are the independent reviewer (and fixer) for lane B510 voice-line-missing in
/data/projects/ffx-unity-wt/voice-line-missing (branch lane/voice-line-missing, ready 55a74dc44, report 66d520517).
Work only in this worktree. Merge ffxu-dev first if it moved, and keep both sides.

Read first: docs/lanes/RULES.md, the brief .scratch/voice-line-missing/B510-voice-line-missing.md (or
docs/lanes/briefs/B510-*.md), .scratch/voice-line-missing/REPORT.md and FINDINGS.md. Diff: `git diff ffxu-dev...HEAD`
(native voice_cue.rs, game.rs/lib.rs hooks, GameAudio, GameHost, GameSettings, AudioReplacementView, VoiceLog,
VoiceLogTests, docs/dev-tools.md).

The lane's claim: at ×2/×4, Lulu's "Well? Let's go!" (hiku08) has a voice window open for one game tick, her worker
never sees it, the standby stays hers, so Cid's next cue is never read (subtitle only) and Lulu's line starts twice.
The fix in voice_cue.rs: a line whose window closes before its start is released; the standby then answers "none";
the released line's late start is refused; a fresh line starts once. Same rule at every speed.

Review hard, then fix what you find (commit each fix, red test first where it is code):
1. Faithfulness: is the release rule something the game itself would do at ×1 (does it change any ×1 behaviour)? The
   lane's ×1 census is 25/25 → 25/25 and devsaves 52, 22, 8, 3, 5 unchanged; check that the census really compares
   reads/starts per cue and not just counts. Any risk of cutting a line that the game plays late on purpose (long
   windows, battle voices, movie voices, FMV-adjacent cues)?
2. The hooks: what exactly do the new hooks intercept in the host, and do they run on every voice call (cost per
   update, allocations, locking)? Is the hook installed only when FFXU runs the game, and torn down on quit/reload?
   Native code is carried patches + our core: no change under upstream/ or the ffx-rust tree.
3. VoiceLog.cs / GameSettings: what new setting or log is this, is it off by default, does it allocate per frame,
   and is it covered by tests? Does AudioReplacementView's change keep replacement audio working?
4. The open root cause (why the window is one tick at ×2+) is in FINDINGS.md: is the fix a class fix for "window
   closes before start" or does it only paper over this one cue? Is there a cheap way to name the other cues that hit
   it (a census over hiku08 is not enough: try at least two other voiced rooms at ×2 with developer saves)?
5. Tests: do the native voice_cue tests (18) fail on the old code and pin the rule (release, refused late start, no
   double start, ×1 unchanged)? Do VoiceLogTests cover anything real?
6. Checks: tools/native.sh clippy and the voice_cue native tests; tools/unity.sh check;
   `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` starting from
   `VoiceLogTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`
   (widen it if it misses a changed test class), then tools/unity.sh test EditMode with it. Write the final filter to
   .scratch/voice-line-missing/filter.txt. Build a player from the merged tree (the lane did not) and run the lane's
   hiku08 ×2 census once on x-boss hidden (FFXU_XLEFT_DIR=/data/shared/ffxu-runs/voice-line-missing, developer saves
   only), as REPORT describes. PID 2496191 / 1664712 are the owner's players; never touch them.

Rules:
- Never push, never run tools/wt.sh land, never edit the main tree. upstream/, ff33, ffx-rust and the game folder are
  read-only.
- The owner report copy in .scratch/voice-line-missing/owner/ is read-only reference; it has no saves; never load an
  owner save. .scratch/voice-line-missing/viewersaves/ holds extracted game data: never commit it, and delete it at
  the end once you no longer need it.
- Run players only via tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs. Never end your
  turn to wait.
- Developer saves only; never open ~/.config/unity3d/.
- Before each commit: restore any re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/; git add;
  python3 -I tools/check-privacy.py; commit. No attribution lines.
- Clean the boxes at the end.

Finish with .scratch/voice-line-missing/REVIEW.md:
- line 1 `land`, `land with follow-ups` or `do not land`;
- line 2 `reviewed head <sha>`;
- then findings, fixes (with commits), checks with numbers, an "Implementer quality (glm-5.4)" section (what the
  lane did well and badly; note it spent a while replaying the game's opening before finding hiku08), follow-ups,
  and an owner-check paragraph (what the owner should try in the build: hiku08 at ×2, Cid's line voiced once).
Commit it last with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head sha and the
filter you ran. Then stop.
