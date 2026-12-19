land with follow-ups
reviewed head d8326abfa

# B545 lua-eval-followups — review

Scope reviewed against the brief's five items: paused writes apply at the park and never inside an update;
budget stops within 5 ms with a correct over_ms and an instruction-limit stop naming its limit; session copies
whole to 65536 counted bytes with the cut marked and logged; one answer drain for every caller with no
cross-talk; native ParkJob thread safety, quit/room-change mid-job, starvation. Plus the room-warp self-test
gap.

Merge: ffxu-dev merged first (28a63… walk-model-physics-2 at 29053ec6a, clean); implementer's ready head was
0f4a30d4d on fd9430826.

## Item 4 (the substantive bug) — fixed by the review

Yes, it was a real bug, and the old tests encoded it as expectation (IsWinAnswer accepted "err developer
saves…" as its own; OwnAnswer accepted any non-win answer while a save/battle wait was pending). Concrete
cross-talk: the panel's devsave wait settled (and failed the loading cover) on the shortcut's win refusal;
the shortcut unset itself on a save refusal and retried a win that may have succeeded; a pending room warp
failed on a battle refusal; HostCostTest's battle wait failed on any unrelated "err".

Fix (ec0d74657): the drain is kind-routed. A listener declares the answer kinds it waits for; Hand gives it
only answers whose line (after stripping "err " for refusals) starts with one of them; Pump still returns the
whole batch, so Take callers filter with RequestAnswers.ForKind. Every settling caller is wired to kinds
verified against the native sources (native/ffx-unity-core/src/map_jump.rs, upstream ffx-host
requests.rs/devsave.rs): GameHost ("developer save"), StateOverlay (PanelKinds/BattleKinds/DevSaveKinds/
WinAndBattleKinds chosen by which request is pending), BattleWinShortcut (WinKinds), RoomGraphView (JumpKinds:
the queued line plus every gate/target/arming refusal), and the Take readers that settle decisions
(HostCostTest, TutorialSelfTest, MultipartBattleSelfTest, RoomWarpSelfTest.TryRefused). The remaining Take
callers only log or census (TorchBob/CaptureHelper/BattleInfo/Gil) and were left unfiltered.
AKindedListenerIsHandedOnlyItsOwnAnswers proves two kinded listeners split one batch correctly, refusals
included; EachCallerKnowsTheAnswersOfItsOwnRequest inverts the old assertions.

Red evidence, honestly: the production fix and the inverted tests landed in one commit, not tests-first. The
old assertions are the red evidence (they asserted the buggy semantics; under the fix they fail), and the
pre-fix semantics are visible in the B545 diff (IsWinAnswer any-"err", OwnAnswer any-non-win).

Allocation: Pump with no listeners still does no drain and no allocation; Hand allocates its listener
snapshot only for nonempty batches (pre-existing); ForKind adds a List+array per kinded listener per
nonempty batch — only while someone is waiting, never per frame idle. The budget check allocates nothing on
the happy path (256-instruction clock, no string formatting until the stop).

## Room-warp gap — diagnosed pre-existing, fixed, now PASS live

Pre-existing: the failing code path (Ready/WaitForField/WaitForWarpButton and the button-disabled FAIL) is
identical on ffxu-dev; B545 changed only the drain reads. Root cause is the foliage reveal hold, which
pauses the game under the room's cover while the field already reads ready — and it engages only once the
room is shown, so the field gate can pass before it starts. Three waits now outlast it (e50ee99ec,
4cfefdd04, d8326abfa): Ready() requires no reveal hold; WaitForWarpButton waits out a held reveal at load
scale, re-selecting to re-ask the gate; WaitForVisualSettle runs to load scale while the hold lasts.
A refusal surviving a clear hold still fails unchanged.

Live proof (x-left, devsave 7, headless, d8326abfa): `--selftest-room-warp` exit 0 — 70→17 (walked 17.9u)
→104 (walked 25.9u) with control, room 3 refused with its own reason. Log:
.scratch/xleft/20261218-163228-2406782.log (holds: bsil00 1877 ms, bsvr00 1727 ms).

## Items 1, 2, 3, 5 — reviewed, stand

1. ParkJob (native/ffx-unity-core/src/game.rs): at_park jobs run on the parked frame holding the boundary
   lock — the same posture as with_parked_boundary; the eval-write job touches only the arena + outcome +
   results locks (no boundary-lock re-entry). Leftover at_park jobs convert to boundary jobs when the park
   doesn't come; only on stopping (quit) are they dropped, mirroring boundary jobs, and the eval caller then
   times out. A room change cannot happen while parked (no updates); the arena persists across rooms. No
   starvation path: pause-end/step/boundary arrivals all convert; the only producer is serialized lua-eval
   writes. Live (x-left, devsave 7): paused write changed the byte in the same call with u0=u1=u2=21 over
   38 frames ("00905a4d"→"00915a4d"→back), logged twice.
2. Budget: 256-instruction clock granularity, Charge timestamps, eval host-credit 0, 400M instruction limit
   for eval with the stop naming its limit. Live: over_ms 0.258 (lua loop @50), 0.016 (host-call loop @50),
   0 (@2000). The tests are real (live EvalSession loops, best-of-three ≤5 ms; ModBudget direct for the
   limit message).
3. Session copies: whole to 65536 counted bytes (table 24, slot 24, 2/key-char, number 8, string 2/char),
   CutMarker in place, one log line per cut. Live: 3000-number session cut logged once. Residual risk noted,
   not fixed: CopyTable's one-pass list detection assumes MoonSharp enumerates the array part first; a list
   converting to a map mid-pass derives keys by enumeration index. Unverified against MoonSharp guarantees —
   follow-up if it ever bites.
5. Native: `tools/native.sh test` 1139 passed / 0 failed / 4 ignored (post-merge rerun); clippy clean
   (exit 0). New native test: park job runs with no update for it; boundary-job panic → "err boundary job
   panicked".

Tests: the new LuaEval tests drive real EvalSession/ModBudget code (not copies) and pin exact byte-cap
arithmetic (2046 values + marker; 24 + 2047×32 = 65528); the drain tests drive the real RequestAnswers and
the real kind arrays/classifiers; the census test is a genuine source scan (>200 files).

## Checks

- `tools/unity.sh check`: ok (three times; after each fix round).
- `tools/native.sh test`: 1139/0/4. `tools/native.sh clippy`: clean, exit 0.
- check-test-filter: ok; final filter in /data/projects/ffx-unity-wt/lua-eval-followups/.scratch/lua-eval-followups/filter.txt
  (LuaEval|Modding|BattleWin|StateOverlay|AllocationWindowsRuleTests|UiOrderTests|HostCostTests|QuitCodes|
  SelfTestRetapGuard|FloatSortGuard|RoomWarp|RoomGraph|Tutorial|MultipartBattle).
- `tools/unity.sh test EditMode <filter>`: 588 total, 587 passed, 0 failed, 1 skipped
  (ModdingTests.Api41EveryFieldResolvesByItsBattleMapWhenTheGameIsThere, pre-existing ignore).
  NOTE: that run is at e50ee99ec; the two later commits touch only RoomWarpSelfTest (a player self-test, not
  EditMode) and compile-checked clean, so the EditMode result stands.
- Live x-left (devsave 7 only): lua probes above PASS; room warp PASS (exit 0).
- Player builds: linux64 succeeded at each fix round (last: d8326abfa, 0 errors).

## Implementer quality (glm-5.4)

Strong, honest work: the REPORT named its own gaps (room-warp failure before any request, the no-id "err"
cross-reach, over_ms including outside overhead) instead of hiding them, and its live numbers reproduce
(paused-write 0 updates over 38 frames; over_ms ≤0.3 here; session cut marker + log). The one real defect is
the item-4 classification, and it is a design miss rather than carelessness: the drain was built correctly
(read-once, listeners, census) but "whose answer is this" was left to per-caller guesses, two of which
guessed wrong and were then encoded in tests. Fixing it in the class (kind routing) rather than per caller
is the right shape. The LuaEval tests are genuinely good (exact byte arithmetic, best-of-three timing,
real sessions).

## Follow-ups

- MoonSharp enumeration-order assumption in CopyTable's one-pass list detection (item 3 residual risk).
- WarpWait.CoverUp does not check RevealHolding either; the self-test is covered now, but other warp waiters
  could meet the same paused refusal. Optional class fix: add the hold to CoverUp.
- over_ms includes overhead outside the budget stop (implementer's own note); it measures lateness at the
  first throw, which is what the brief asks, but a reader should not read it as pure in-budget overshoot.
- Full `--selftest-room-warp` matrix/refusals modes and the post-land full EditMode run are the lander's.

## Owner checks

Nothing new for the owner's eye: --battle-win, the F12/state panel's Save/Win/Battle buttons, and room-graph
warps now settle only on their own answers (a fix, not a look); the room-warp self-test passes again. No new
stills (the warp run took none; no visual change).

review fixes: ec0d74657 (kind-routed drain), e50ee99ec + 4cfefdd04 + d8326abfa (reveal-hold waits).
reviewed head d8326abfa; merged ffxu-dev at 29053ec6a before reviewing.
