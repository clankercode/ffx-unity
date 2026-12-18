You review lane B537 arena-region-counts in /data/projects/ffx-unity-wt/arena-region-counts (branch
lane/arena-region-counts, head ee7c84465: code 2494ad8f2 + the REPORT). Work only in this worktree. Effort: high.

Read docs/lanes/RULES.md, the brief docs/lanes/briefs/B537-arena-region-counts.md and
.scratch/arena-region-counts/REPORT.md. Then review `git diff ffxu-dev...HEAD` (native arena_names.rs, maps.rs,
arena_help.rs; C# ArenaRegion, ModHost.Api52, ModState, ModManifest, ModRuntime, ModWindows, ArenaHelperSelfTest; Lua
arena-helper; docs/modding.md; tests). Fix what you find (commit each fix with a test that fails before it), and
review it for:

1. The one progress rule. A region is done only when every fiend is at its arena max (10/10). Unknown fiends are shown
   as a count but never make a region look done. Check every place that shows a region's progress: Regions cards, the
   field counter, the dimmed/done state and Completionist (B400/B554) if it counts regions. They must all use the same
   function, with no second copy. Check the owner's cases: Macalania 8/10 (iguion 9, xiphos 8), Calm Lands 4/9 and
   Stolen Fayth Cavern 6/9. Also check a region with every fiend at 10 but some unknown, a region with 0 known, and
   counts over 10.
2. Area names 11, 13 and 14 (Gagazet, Inside Sin, Omega Ruins). They must come from the game's own text where it has
   one. Where they don't, say why the source is right (the brief: no keeper screen for those). Check every language
   the game ships, and check that nothing hard-codes English where game text exists. The census of names in
   arena_names.rs (652 lines) is large: is it data the game has, or a hand-made table? Hand-made English names for
   every language would be wrong.
3. The new cards-list layout rule in `ModWindows.FitRoomItems`. It now changes every mod's `cards` list, not only
   arena-helper's. Find every shipped mod and test window that uses a `cards` list (grep StreamingAssets/mods and the
   tests). Check that each still lays out right:
   - a window that isn't resizable;
   - a list with `max_height`;
   - two lists in one window;
   - a cards list next to a `List`;
   - a cards list in the Esc › Mods page, not a floating window.
   Is the "2 px short, bound 8" layout test proving the class? Plant a regression (the old fixed cap) and check that it
   fails. Check for per-frame allocations or layout passes in FitRoomItems (UI rules: no per-frame work when nothing
   changed).
4. API 52 (ModHost.Api52.cs): is it versioned, documented in docs/modding.md and changelogged as the other API bumps
   are? Is it read-only and inside the Lua budget?
5. Timing: B523WorstProfile... (< 50 ms) is a known wall-clock flake, owned by lane B557 wallclock-tests. Don't loosen
   it here. If it fails in your run, rerun it alone and report both results.

Checks:
- `tools/unity.sh check`.
- Native: `cargo clippy` and the native tests the lane's chain uses (see .scratch/arena-region-counts/chain13.sh).
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`, then `tools/unity.sh test EditMode "<filter>"`
  covering ArenaHelper, ModWindows, ModdingApi50/52, Modding, Completionist, and any class you touch. Report
  total/passed/failed/skipped from the result XML.
- One live check through `tools/xleft.sh` (x-left first), developer save 82 only, with
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/review-arena-region-counts`: the Regions tab at the default size and at
  380x820, plus one other mod window with a cards list if one ships. If you change the layout, take stills and say
  where they are. Clean your run folders afterwards.

Rules:
- Never push, never run tools/wt.sh land, never edit the main tree (/data/projects/ffx-unity).
- Never open ~/.config/unity3d/ or owner saves. The owner report folders hold text and screenshots only.
- Never use pgrep -f, pkill -f or killall; kill only PIDs you started.
- Before each commit:
  1. restore any re-saved Settings/*.asset and ProjectSettings/*.asset;
  2. run `git checkout -- unity/FFXUnity/Packages/`;
  3. git add;
  4. run `python3 -I tools/check-privacy.py`;
  5. commit with no attribution lines.
- Merge ffxu-dev if it moves.

Finish by writing .scratch/arena-region-counts/REVIEW.md:
- line 1: `land`, `land with follow-ups` or `do not land`;
- line 2: `reviewed head <sha>`;
- then findings, fixes with commits, checks with numbers, follow-ups, and an owner check line (what the owner should
  try in a build, or "none").
Commit it last with `git add -f`. The working tree must be clean afterwards (`git status --porcelain
--untracked-files=no` prints nothing). Send the first line of REVIEW.md, the head sha and the filter you ran to
"ffx-unity" with SendMessage, then stop.
