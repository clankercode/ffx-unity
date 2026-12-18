You are the independent reviewer (and fixer) for lane B554 completionist-regions in
/data/projects/ffx-unity-wt/completionist-regions (branch lane/completionist-regions, ready 2bd1bd909, head 03d7b1b47).
Work only in this worktree. Merge ffxu-dev first if it has moved, keeping both sides.

Read first:
- docs/lanes/RULES.md
- docs/lanes/briefs/B554-completionist-regions.md
- .scratch/completionist-regions/REPORT.md
- the diff: `git diff ffxu-dev...HEAD` (completionist main.lua, ModHost.Api49.cs, completionist.rs,
  CompletionistModTests.cs, ModdingApi49Tests.cs, CompletionistSelfTest.cs, docs/modding.md)

Review hard, then fix what you find. Commit each fix, with a red test first where the fix is code.

1. **Against the brief.** Every Completionist member line must say *what* is left, not only whose, in every group
   (the census table in the REPORT). Check:
   - the celestial weapon names come from game text for every language (the `w_name` record/column mapping is right
     for all seven characters, not only Tidus), with the fallback when the read fails, and the read is cached, not
     repeated every update;
   - Sin as its own region (destination 16) agrees in C#, native and Lua, and Bevelle's members now show under
     Highbridge (18). Is anything else that read the old "bevelle" region for destination 16 now wrong (other mods,
     the NavMap API docs, the API version/changelog)?
   - Cavern of the Stolen Fayth and Remiem members are under Calm Lands, as the owner asked.
2. **The lead's finding, fix it:** in `live/airship-row20.png` the Calm Lands card cuts off its third line
   ("· Monster Arena: Every Arena Creatic…"). Fix the class: no card line may be clipped at the card edge, at any
   window size and both languages the mod shows. Wrap to a second line, or widen within the screen; don't shorten
   the text. Add a check (unit test on the layout, or a self-test assertion) that fails on the old card.
3. **Tests.** Do the new tests fail on the old code? Do they test the real mod and API, not stand-ins? Any
   allocation per update?
4. **Checks.**
   - `tools/unity.sh check`; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` starting from the
     lane's filter in REPORT.md (widen if needed); `tools/unity.sh test EditMode <filter>`. Write the final filter to
     .scratch/completionist-regions/filter.txt.
   - Native: `cargo test --release -p ffx-unity-core --lib completionist` (and clippy on the crate) since
     `completionist.rs` changed.
   - After the card fix: one live run on **x-left** first
     (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/review-completionist-regions tools/xleft.sh --host x-left ...`,
     developer save 108, `--mods --assume-focus`), new stills of the Calm Lands and Zanarkand Ruins cards; x-boss
     hidden only if x-left's slots are full. Describe each still in words and measure the card text box against the
     card edge.
   - PIDs 2496191, 1664712, 3191551 and 3437089 are the owner's players. Never touch them.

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

Finish by writing .scratch/completionist-regions/REVIEW.md:
- line 1: `land`, `land with follow-ups` or `do not land`;
- line 2: `reviewed head <sha>`;
- then: findings; fixes, with their commits; checks, with numbers; an "Implementer quality (muse-ember)" section;
  follow-ups; an owner-check paragraph (what the owner can try in a build); the paths of any new stills.

Commit REVIEW.md last, with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head
sha and the filter you ran. Send it to "ffx-unity" with SendMessage, then stop.
