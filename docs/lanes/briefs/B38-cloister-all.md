# Lane B38 `cloister-all`: the cloister skip in every Cloister of Trials

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test box through `tools/xleft.sh`, commit messages without attribution lines). Then read
`docs/lanes/briefs/B33-cloister-skip.md`: this lane finishes it.

## Why

The owner, 2026-12-05: "does cloister-skip cover all cloisters of trials or just besaid? cause we want it to cover
all of them."

B33 (landed e130387) has every trial in its tables (`native/ffx-unity-core/src/cloister.rs`: Besaid 122, Kilika 108,
Djose 214, Macalania 239, Bevelle 306, Zanarkand 320, with their steps), but:
- only Besaid was run live (all three choices, on the owner's saves 7 and 8);
- the Destruction Sphere chests of Kilika, Djose and Macalania aren't known, so "Skip it + Destruction Sphere" is
  greyed there.

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **Get into each unfinished cloister.** Developer saves just before them (from the sweep's logs: save, map,
   story):
   - Kilika: save 18 (map 96, story 333; done is 344).
   - Djose: none found between story 845 and 998; look at saves 44-47 (`--list-devsaves`) and walk.
   - Macalania: save 57 (map 106, story 1504) or 58 (map 80, story 1545; done is 1550).
   - Bevelle: save 71 (map 182, story 2135; done is 2145).
   - Zanarkand: save 98 (map 316, story 2767: the exact stall state B33's fallback handles) or 97.
   Walk the player in with the repo's walkers (`MapSelfTest`'s exit walker, `--pose-walk=MAP`), or add a small
   self-test step that does. For each, save a pack inside the unfinished cloister (`--loadpack` saves) under your
   lane's `.scratch` so the checks below start there. Say which ones you couldn't reach and why.
2. **Run the skip live in each.** "Skip it" from a fresh load of each pack: the trial completes, the story reaches
   the done value, and the room changes to the next. "Play it myself": nothing changes. For Zanarkand, check the
   stall fallback fires only in its known state. A picture of each panel and each end, and one 60 fps clip of a
   skip other than Besaid's. Fix what breaks, with tests.
3. **The missing chests** (B33's stretch step 4). Find the Destruction Sphere chest of Kilika, Djose and Macalania
   (worker, entry and opened bit) by reading each room's script with ffx-rust's tools, as B33 found Besaid's,
   Bevelle's and Zanarkand's. Add a chest only once you've seen "Skip it + Destruction Sphere" take its prize live
   (item in the inventory, bit set). Any chest still unknown stays greyed with its reason.
4. **The prize's name** (BACKLOG, UI polish, "An item's name came out in Japanese on an English run"): if the cause
   is small and the cloister's "Prize taken" line shows it, fix it here (it may be the text table the run picks, not
   the cloister code). Otherwise leave it and say what you found.

## Checks

- Native: `tools/native.sh test` and `tools/native.sh clippy`. Unity: `tools/unity.sh check` and
  `tools/unity.sh test` (EditMode, 0 failed).
- The 3-save sweep (7, 15, 27) stays exact at ×1.
- Besaid still passes all three choices (the owner's saves, as B33 ran them).

## Files you own

`native/ffx-unity-core/src/cloister.rs` and its tests, `Runtime/UI/Cloister/`, the cloister self-test, and any small
walker or self-test addition you need. Merge `ffxu-dev` before you start and again before you say ready. Unity
re-saves settings assets during checks: restore them before committing (RULES).

## When done

Commit on `lane/cloister-all` (one commit per step), then write `.scratch/cloister-all/REPORT.md` in your worktree:
per cloister, how you got in, what each choice did live, the chest (found or not), the pictures and clip, the checks
with their numbers, and anything left over. Write the report last: the lead's watcher wakes on it.
