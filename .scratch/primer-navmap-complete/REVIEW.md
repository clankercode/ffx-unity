land
reviewed head 7bb925c3f (implementer head 32fbdce05 + ffxu-dev merge 7bb925c3f; the lane's own code unchanged)

## Review of B440 primer-navmap-complete (implementer ready 32fbdce05)

Merged `ffxu-dev` first (merge commit 7bb925c3f; clean, brought PartyPicker/MessageView/doc changes,
nothing touching primer-helper or its tests, no conflicts).

### Brief checklist — all pass

- **26/26 on map 382: no window, open one closes.** The `draw()` NavMap branch returns early when
  `guide.count(known) == 26`, after `sync_menu(known)` + `close_window()`. Covered by the new
  `B440NavMapShowsNoWindowOnceAll26PrimersAreKnown` (load at 26/26 → empty; 25/26 open → 26/26 → empty).
- **Comes back folded below 26.** The redraw guard sees `window_open == false` and reopens with
  `collapsed = not nav_open`; the test asserts folded with title "Al Bhed Primers 25/26", then back below
  26 again ("Al Bhed Primers 24/26"). A player-unfolded window returning unfolded is B399's
  remember-for-the-session behaviour, kept.
- **Nothing changes outside the NavMap.** The pinned-window/sphere path below the NavMap branch is
  untouched; the sphere's "[Known: 26/26]" test (ModdingApi27Tests ~l.339) and the Esc › Mods 26/26
  check (section left with only `toggle-nav`) still pass unchanged.
- **No per-frame allocations or extra work in `draw()`.** At 26/26 steady state per draw:
  `primers.known()` (one host call, pre-existing shape), `guide.count` (memoised on the mask),
  `sync_menu`'s early-return guard (after one `names_stamp()` host read — the same per-draw cost the
  pre-existing NavMap path at 25/26 already paid). No new allocation class; no window item work.
- **The test really fails without the fix.** The implementer's before-run
  (`.scratch/unity-EditMode.s1jrrgUu.xml`): 55 total / 53 passed / 1 failed / 1 skipped —
  `FFXU.Tests.ModdingTests.B440NavMapShowsNoWindowOnceAll26PrimersAreKnown`, "26/26 on the NavMap: no
  window — Expected: <empty> But was: < <FFXU.Modding.ModWindow> >". I checked the XML directly.
- **The updated B399 test still checks what B399 wanted below 26.** Only its 26/26 tail changed (was
  "title and one line", now "window closes"); every below-26 assertion (fold by default, placement,
  unfold remembered, `toggle-nav`) is intact.

Good catch by the implementer: the brief's test filter (`ModdingApi27|Primer|…`) does not match the
B399 NavMap test names, so the review run adds `NavMap` — otherwise the updated B399 test would not run.

### Fixes

None. No findings.

### Checks (run by the reviewer, one at a time, nice -n 15)

- `tools/unity.sh check` → "FFXU compile ok", exit 0 (`.scratch/primer-navmap-complete/review-check.log`).
- `tools/unity.sh test EditMode "ModdingApi27|Primer|NavMap|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  → exit 0, **58 total / 57 passed / 0 failed / 1 skipped** (the game-gated
  `PrimerScanTimeOnTheDeveloperSaves`); the B440 and B399 NavMap tests ran and passed
  (`.scratch/primer-navmap-complete/review-test.log`, XML `.scratch/unity-EditMode.VloMUya3.xml`).
- No live run needed (nothing exposed to Lua; the change is inside the bundled mod).

### Follow-ups

None.
