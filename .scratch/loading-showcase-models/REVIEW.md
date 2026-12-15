land with follow-ups
reviewed head c0452c29c

# B414 loading-showcase-models: review (Opus, effort high)

Reviewed the lane at c0452c29c, merged with ffxu-dev at d34bbfe41 (both sides kept, no conflicts), then fixed
in 4 commits (branch head before this file: 3c7bde136).

## Findings

1. **Extraction (AeonModelCache → ResidentModelCache): faithful.** The facade's API, queue, yield rules, framing,
   borrow/return, metrics and Dispose behave as before. The one type change (`StagedEntry.Borrower`:
   EnemyModelPreview → `IAeonBorrower`) is a widening that EnemyModelPreview implements. Aeons page and summons
   borrow and return exactly as before. One cost regression came with the extraction: `Disabled` built
   `"no-" + flag` and scanned argv on every frame for each cache (fixed, c5fcfb1de).
2. **Spoilers (bug, fixed 8606eb37a).** Both caches stage every party member and every aeon at startup, and the
   picker drew from all of them. The lane's own live run (post-Valefor devsave 7) showed Ixion (s006) and Ifrit
   (s008). The picker now draws only those the save has joined (`PartyMember.Joined`, 0-6 party, 8-17 aeons); an
   unreadable save draws none.
3. **Borrowing: sound, two holes fixed (eba21e724).** A borrowed entry is taken only when `Borrower == null` and
   never stolen; previews skip it while it is busy. The screen returns it in `Release()`, which runs on every hide
   path: the fade to 0 after a finished load or a battle start, and `LoadingScreen.Clear` on quit to title, a
   stopped game or a failed load (`Tick` calls it when the host is not running). Holes: (a) the caches are disposed
   in `StateView3D.OnDestroy`, and a screen still holding a borrow then touched a destroyed entry; it now drops it;
   (b) on F7 the stale-draw rebuild copied the entry's own stale list back, so it rebuilt every frame; it now
   rebuilds the entry's list from its instance.
4. **Memory: the "+131 MB" is double-counted.** The two preloads ran at the same time (6.2-6.4 s each, same
   window), and each logs process allocation growth, so each saw the other's: +65.5 MB each is one ~65 MB figure
   counted twice. Landed aeon-only runs log +17 MB, so the party's real share is ~48 MB. The party preload now runs
   after the aeons' is done (c5fcfb1de), so each logs its own figure; it stays off below 8 GB of system memory
   (logged once); `--no-party-preload` skips it entirely (checked: `Disabled` gates `TickPreload` before any queue).
   **Lazy (first loading screen) instead: no.** A lazy preload would import and frame 7 models during the first
   wait, which is exactly what the screen must never add to (README: "never starts an import"); it would also make
   the first screen's party pool empty. Keep it in the background, after the aeons', capped by memory.
5. **Cost.** The showcase render is the existing CommandBuffer path at ≤30 fps; the lane's run logs 0.13-0.93 ms
   mean, 7.03 ms max (one first frame of c003). The "faster than baseline" claim is **not like for like**: one run
   each side, different players (a66a0ff2 vs the lane), the baseline log is not in the worktree, and no GPU-others
   line. It cannot be cited. The like-for-like baseline (`--no-showcase`, same player, same box) could not pass the
   lane's check (it demanded 6 showcase screens); fixed in 3c7bde136. Live comparison below.
   No per-frame allocation: the idle preload tick is now 0 B (test), the picker reuses its lists.
6. **Picture gates 1.2/1.5 s → 1.0 s: safe.** They only decide when pictures are taken; the pass is decided by the
   wait itself, the list fitting its box and (with the showcase) 6 screens. A slow path still fails on its time and
   is still pictured (the list picture now fires earlier, not later).
7. **Lone model (fixed 8606eb37a).** "Never the model just shown" left the second screen empty when only one model
   was resident (one held weapon early in the game). It now shows it again.

## Fixes (commits)

- 8606eb37a show only met party/aeons, repeat lone
- c5fcfb1de party preload after aeons, 8 GB floor (+ Disabled read once)
- eba21e724 borrowed model survives teardown, F7
- 3c7bde136 --no-showcase loading check can pass
- (this file) review

## Tests

- New (6): TheJoinedMaskIsReadFromTheSave, APartyMemberOrAeonNotJoinedYetIsNeverDrawn,
  ALoneResidentModelIsShownAgainRatherThanNothing, TheIdlePreloadTickAllocatesNothing,
  ASmallMachineKeepsThePreloadOff, AScreenHiddenAfterTheCacheWasDisposedReturnsNothingAndThrowsNothing.
- Fail before: on c0452c29c the joined test draws s006/c007 (no mask exists), the lone test returns null on screen 2,
  the alloc test sees the per-tick `"no-" + flag` string, the small-machine test has no minimum to pass. The
  teardown test is a guard (the old code did not throw in EditMode because `Release` only nulls a destroyed pivot's
  borrower), kept to pin the path.
- `tools/unity.sh check`: compile ok.
- `tools/unity.sh test EditMode "Showcase|ModelCache|Aeon|Loading|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  180/180 passed.

## Live

x-left, player 3c7bde136, devsave 7, the REPORT's `--loading-check` command (`--loading-next=10`, 10 extra saves).

- Showcase: **PASS**. First visit 1.69 s (screen up 1.19 s, 86 files, list fits its box); 6 showcase screens; gear,
  party and aeon pools all pictured. Aeon pool a=1 on devsave 7 (Valefor only) growing to 5 as later saves load: the
  joined filter at work; no s006/s008 on the early save. Party preload now starts after the aeons' (aeons 5.74 s
  +51.7 MB, then party 2.23 s +14.0 MB; before: both +65.5 MB overlapping).
- Baseline `--no-showcase`, same player and command: **PASS** (could not pass before 3c7bde136). First visit 1.59 s
  (screen up 1.09 s), showcase screens 0.
- 1.69 vs 1.59 s is one run each and inside run-to-run noise (room 1 alone was 2.13 vs 2.47 s the other way):
  the showcase does not measurably lengthen the wait, and it is not faster either.
- Render cost per screen, main thread mean 0.35-1.54 ms, except one s003 screen at 10.60 ms mean / 58.22 ms max
  (20 draws, while a gear spare was being staged). Max frames of 11.96 ms (f002 first frame) and 48.50 ms (c001)
  also appear. Follow-up below.
- Stills viewed: gear f002 (chest), party c001 (Tidus mid-pose), aeons s001 (Valefor), the list pictures: all
  well framed, lit, on the dark backdrop, text clear. Quick-change pictures are black by design (screen up 0.00 s).
- Log scan: 0 exceptions/errors both runs.
- Box folder removed (`xleft.sh clean --all`).

## Follow-ups

- Leak count over 20 loads (renderers/meshes/materials) was not run live; the borrow path creates nothing per screen
  (the gear path's instances are destroyed in `Release`, covered by the lane's tests). Worth a `--loading-extra`
  20-swap run with an object census.
- A like-for-like timing (3+ runs each, `--no-showcase` vs showcase, same player, `--exclusive`) before claiming
  the showcase is free or faster; the REPORT's "faster" line should not be cited.
- Showcase render spikes: s003 10.6 ms mean / 58 ms max, c001 48.5 ms max, f002 first frame 12 ms. Probably the
  first draw of each model (shader/material warm-up) or a spare being staged in the same frame; worth a look so the
  screen never adds a long frame during a wait.
- F7 during a showcase was checked in code and a test, not live.
