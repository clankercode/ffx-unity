land with follow-ups
reviewed head 2a0134a2e
land head d7a973861 (the code; this file is committed on top of it)

# B530 lua-eval: review

Reviewer: glm-5.4, effort high. ffxu-dev was merged twice while the lane was open (57f7d0c8e, 262d6bd68;
one conflict, ModRuntime.cs, both sides kept). Nothing is pushed. Nothing of the game is in these
commits; both live transcripts stay in `.scratch/lua-eval/` (`review-live-raw.txt`,
`followup-live-raw.txt`) and are not committed.

## Verdict

Land with follow-ups. The lane built what the brief asks for and its gating is sound, but a wait held the
game's frame, a memory read answered zeros for bytes it did not read, and the tests pinned too little to
show either. All of it is fixed on this head, red test first where a test could be red. What is left is
under follow-ups and blocks nothing.

## Safety

1. Reachable only when asked (read, pinned). `LuaEvalServer.Install()` is called once, at boot. A release
   build compiles the server out (`#if FFXU_RELEASE && !UNITY_EDITOR`) and `Install` returns after a
   warning line. A development build without `--lua-eval` returns before anything is allocated: no
   GameObject, so no component and no `Update` or `LateUpdate` of this lane. With the flag in a build
   that is not a development build the gate refuses. Pinned by `ReleaseGateRefusesWithoutDevBuild` (red
   with the gate's answer turned around) and `ReleaseBuildCompilesTheChannelOutAndTheServerNeverWaits`.
2. A normal mod cannot reach `ffxu.dev` (read, pinned). The table is set on the eval session's environment
   only, which is built per call and never given to the mod loader. `ANormalModNeverGetsTheDevTable` asks
   from inside a real mod's own script, at load and in its update handler: nil. An eval script has the
   mod API but no `ffxu.store` and no toast (`EvalEnvHasFullApiButNoStoreOrToast`), and no events:
   `ffxu.on`, `ffxu.off` and `ffxu.task` raise (`EvalScriptsHaveNoEventsAndSaySo`). Live: `io` is nil,
   `os` has its clock only, `os.execute` is nil, and `require` of anything answers "missing" (the eval
   has no folder to load from).
3. Memory is whole or refused (read, native rule tests, pinned, live). Native `ffxu_eval_read` and
   `ffxu_eval_write` check a range against the mapped regions of the game image before touching it. One
   layer under it, `EvalMemory.ReadBytes` padded a short read with zeros, so bytes that were not read
   looked like zeros: that is an error now (`AShortMemoryReadIsAnErrorNeverZeros`, red first). A write
   lands only at a frame boundary, whole, and its outcome (old and new bytes) comes back through the
   eval's own result slot. Live: an address outside the image is refused, an unmapped one is refused with
   "nothing read", one inside the image that is mapped and zero answers zeros; two same-value writes
   (4 and 80 bytes) logged old and new values and read back unchanged.
4. Channel (read, pinned, live). The folder is `<data>/lua-eval`, inside the run's data folder, mode
   0700; a symlinked folder turns the channel off. Every file is 0600 from its first byte (created new
   with O_EXCL and mode 0600, or .NET CreateNew and chmod), the screenshot included since F19. A reply
   is written under a temporary name and renamed, and a stale file or link under that name is removed
   first. A link at the request's name is deleted unread; a request is taken once and may be 4 MiB at
   most, measured on the open file; ids are checked; what an earlier run left is swept at start and a
   file older than 10 minutes every 60 seconds; a request without a valid id, or one that is not JSON
   at all, is dropped with a line in the player's log (F20 for the lenient rest). The live runs saw the
   modes, each kind of drop, the planted links and a clean `stop`: no request, reply or temporary file
   was left.
5. Cost when off (read; not measured, there is nothing to measure). Without the flag the one call at
   boot returns at its first statement after the build check. No component exists, so nothing polls and
   nothing allocates per update. The state reads of F5 run only when the server is installed or a
   running mod asked for that API.

## Findings and fixes

Evidence: *read* = found by reading the code; *red* = a test written first, which failed on the lane's
code (an EditMode result file is named by its id).

F1 (important). A wait held the game's frame. `ffxu.dev.wait(n)` slept and stepped the paused game inside
    one host frame, so the frame did not end until the wait was over. *read*. Fix ebb0e7751: a call
    takes one slice per game frame and a wait yields to the next frame. Pinned by
    `CallTakesOneSliceAFrameAndNeverBlocks`, `LaterSlicesSeeTheCurrentHostState`,
    `LuaYieldsOfAnyShapeAreWaited` and a source pin in the server. Live: `wait(30)` is 31 slices.
F2. The eval's throwaway mod was never dropped and what its script asked the host for was left asked.
    *red* (fDmrzvcb: 12 tests, 8 passed, 4 failed). Fix ebb0e7751; pinned by
    `CallReleasesWhatItsScriptAskedTheHostFor`.
F3. A read outside a mapped region answered zeros. *read*, native rule tests red first. Fix 21faa99a9
    (refused whole, with the reason). The layer under it padded a short read with zeros: *red*
    (6xQ2Vdtp: 27 tests, 25 passed, 2 failed), fix 6c70d41cc.
F4. A write went to the arena unchecked, and its outcome came through the shared mod request queue, where
    a take could lose it. *read*. Fix 21faa99a9: checked write, own slot behind `ffxu_eval_write_result`.
F5. The state reads that run only when a mod asks for an API (capture, region, battle scene, magic urn,
    mix events) never ran for an eval session, which always saw them empty. *read*. Fix 1ef699275.
F6. A chunk without a return value answered the string "nil" where the reply says `null`. *red*. Fix
    ebb0e7751; `ScriptWithoutReturnValueAnswersNull`.
F7. A `wait_until` that timed out hid the condition's own error. *red*. Fix ebb0e7751, then 1a0f86cbf;
    `WaitUntilTimeoutNamesTheConditionsError`. Live: the timeout says "in ffxu.dev.wait_until (its last
    error: ...)".
F8. `ffxu.on`, `ffxu.off` and `ffxu.task` were accepted silently in an eval, where no event fires.
    *red*. Fix ebb0e7751; `EvalScriptsHaveNoEventsAndSaySo`.
F9. The budget covered the first slice only: after a wait a script could loop for good. *red*
    (GNmdCzQH: 362 tests, 361 passed, 1 failed). Fix ebb0e7751; `BudgetAppliesToEverySlice`.
F10. The channel took what it found: nothing refused a link at the request's name, a stale file was
     never removed, an unknown command got no answer. *read*. Fix ebb0e7751 and a1137afc1; pinned by
     `ARequestRunsOnceAndAPlantedLinkIsNeverRead`,
     `AStaleHalfWrittenFileGoesEvenWhenItIsADanglingLink` and source pins in the server.
F11. Replies were not bounded: the log, a session copy, and a host exception's message and stack.
     *read*. Fix ebb0e7751 (log 500 lines, session copy 2048 units, 32 named sessions) and a1137afc1
     (error 4096 characters, traceback 16384, 64 frames); `TheLogAndASessionCopyAreBoundedLikeTheReply`,
     `ANamedSessionStaysSmallDataInStringsValuesAndCount`.
F12. "Traceback" was the error message a second time; a script's error did not carry its call stack, and
     a budget stop had neither position nor stack. *read*. Fix a1137afc1, 4c5decc18 and 6c70d41cc; a
     frame is placed where the interpreter keeps a position for it and named where it does not.
F13. B310's guard test was broken by the lane and never seen: the lane's filter left `Modding` out. *red*
     (GQfdZm3S: 360 tests, 357 passed, 3 failed under the lane's filter plus `Modding`). Fix ebb0e7751.
F14. The client wrote a request over one the player had not taken, and on x-left left the reply there.
     *client tests red* (10 failures and 10 errors of the first 22 on the lane's client, 4 more before
     a4c3cc435). Fix 44f85eaa4, f18ce7e41, a4c3cc435; `tools/tests/test_lua_eval_client.py` has 26
     tests, no player and no ssh.
F15. The tests pinned too little to show any of this: 8 EditMode tests, none for the client. Now 27 and
     26. With 9 faults planted at once, the 10 rules each went red (11 tests in all).
F16 (the review's own). The first check chain of this review read a test result through a pipe, which
     hid a failing step; every script now fails per step and reads its result XML.
F17 (the review's own). A native test of 21faa99a9 was inserted between its `#[test]` and its function,
     so it never ran. Fix a890a7b40.
F18 (the review's own wrong claims, each corrected by a test run):
     - the first traceback formatter printed `[unknown]` for every frame without a position and `?` for
       a frame without a name, and its tests asked for a position a frame. The interpreter keeps one
       for a lower frame only sometimes (the source ref of the instruction after its call; none after
       a call that is a whole statement). Fix 6c70d41cc.
     - a dangling link under a reply's temporary name was listed as a fault. It is not one on this
       runtime: `File.Exists` answers true for a dangling link on Unity's Mono, so the lane's guarded
       delete removed it too. The unconditional delete stays as hardening, pinned by a test.
     - three test lines read the reply caps from the host's class; they are the session's (c5720d05b).
     - the tests' frame counter missed every frame that is placed (d3b6608ea, 537f6f6ac), and `ffxu.on`
       was taken for a nameless callback (it has the Lua name `ffxu.on`).
     - the planted fault for F7 turned around a second copy of the condition's error that no test could
       see go (1a0f86cbf, F21).
     - a commit did not compile (a namespace, 69d1dbe2c).
     - the helper that watched the client's ssh path against a stand-in player looked in the wrong
       folder, and a request built by hand for the over-cap check was too long for the shell. Both were
       the review's tools, not the lane's.
F19. A screenshot landed 0664: the player writes it itself, under its umask. *live*. Fix d7a973861: the
     file is made first, 0600, and the player writes into it. Live after: mode 600, a PNG signature.
F20. The docs (written by this review) said a request that does not parse is dropped. Live, a truncated
     request that still has its id is read leniently: it ran an empty chunk and answered `null`. The
     behavior is harmless and stays; the docs say it now (d7a973861).
F21. A timeout appended the call's last condition error to every later wait's message, so a plain wait
     or a write wait that timed out after a condition had raised and passed reported that old error.
     *read*. Fix 1a0f86cbf. Not red first: the plain wait's wall-clock timeout cannot be reached by a
     test before the frame cap. The pin (5e172a9e1) was green before and after.

## Checks on this head

- EditMode, the lane's filter plus `Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindows
  RuleTests|UiOrderTests`: 396 of 396 passed (zYmUNGq1.xml at 1a0f86cbf; oBhDgAUT.xml at d7a973861, the
  head that is landed).
- `LuaEvalTests` alone: 27 passed (quick step). Planted faults: all caught (the gate, the traceback, a
  counted wait, the condition's error in a timeout, `ffxu.on` taken silently, the log cap, a call
  keeping its host asks, the error cap, a short read padded).
- `python3 -I tools/check-test-filter.py` ok for both filters; `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`, a full Unity build, twice (1a0f86cbf,
  d7a973861).
- Native at 1a0f86cbf (no native change after): clippy clean; 1103 passed, 0 failed, 4 ignored over 28
  result lines (the core crate 1002 passed); build and install into the Unity project; 344 `ffxu_`
  exports, every `ffxu_eval_*` of the headers among them.
- Client: `python3 -I tools/tests/test_lua_eval_client.py` ran 26 tests, ok (run once more before this
  file was committed).
- Privacy check before every commit; Unity's re-saved Settings, ProjectSettings and Packages files were
  restored before each one.

## Live runs (hidden x-boss, developer save 7, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/lua-eval`)

Values are not repeated here, only what kind of answer came back.

- Round trips, 20 of `return 1`: as the reply reports it, median 2.5 ms, mean 4.1, least 2.1, most 12.5;
  client start to answer on the wall: median 80 ms, most 120.
- Replies: `null` for a chunk without a value, a list for a tuple, the log for `print`, a session table
  kept across calls (stored, then read back as the next number).
- Waits: `wait(30)` 31 slices. Under `pause(true)` the update counter moved by 2 when the pause was
  taken and then held; `step(3)` under pause moved it exactly 3; `step(3)` while running answers ok.
- Refused, each with an error and a traceback: an event, a task, a read outside the image, an unmapped
  read, a warp to a room without an event name (with the reason).
- Errors: a raised error is placed and names `error`; nested statement calls are named without a
  position; a budget stop is placed with its stack; a `wait_until` timeout names its condition's error.
  A 50 ms budget stopped its loop at 65 ms.
- Across a room load: a request right after an accepted warp answered in one slice with the old room; a
  request that ran 241 slices through the load answered with the target room. (The first run's warp was
  refused because the game was still checking its state after boot.)
- At boot: the first request is not held up; it answered a Lua error at once (the party table was still
  empty). A warp was accepted on the 12th try, 4.1 s after boot.
- By hand: an unknown command is answered; a request of 5 MiB is dropped unread with a log line; one
  without an id and one that is not JSON are dropped with a log line; a planted link at the request's
  name is deleted unread and its target stays; a dangling link under a reply's temporary name goes and
  the reply lands; replies are mode 600. `--devsave 0` is refused by the client (developer saves only).
- `stop` clears the session file; `once` boots, answers and quits; no request, reply or temporary file
  is left behind.
- x-left, the client's ssh path against a stand-in player (no player was run there): one round trip in
  0.39 s, the reply taken, the channel folder left empty at mode 700.
- Not looked at: the pixels of a screenshot (signature, size and mode only).
- Boxes after the review: the run folder above is removed (it held the synced player and classic data).

## Implementer quality (muse-ember-1.1 trial)

Well:
- The brief was followed to the letter: flag and build gating, the channel compiled out of a release
  build, a throwaway environment that reuses the mod sandbox without an API number.
- The red-first multi-frame test of the lane was a real one, and the bare-yield shape was found live.
- The docs and the RULES pattern were written, and the report carries a redacted live transcript and
  honest notes on what was not verified.

Badly:
- The wait slept inside the host's frame and stepped the paused game itself: the one thing the brief
  said must not happen.
- The eval mod was never stopped; reads outside memory answered zeros; a write was unchecked.
- Events were accepted where none can fire; a timeout hid its condition's error.
- The channel and the client were light on hygiene: a request written over an untaken one, no test
  for the client, replies and session copies unbounded, "traceback" not a stack, a screenshot 0664.
- A neighbouring lane's guard test was broken and not seen, because the filter did not include it.
- "Measure the cost when off" was answered structurally (rightly, as it turns out, but without saying
  that there was nothing to measure).

## Follow-ups (none blocks the land)

- A real x-left player run of the client's ssh path: only a stand-in was run.
- `ffxu.dev.shot`: signature, size and mode were checked, the pixels were not.
- A session's tick-time flags are not filled in.
- `latest.stamp` can race between concurrent xleft runs (not this lane's, it shows here).
- A write call has no Lua-visible return value; the outcome is in the reply's log.
- A write while paused waited about 60 host frames for the game's frame boundary (2 when running).
- `ffxu.state.speed` read in the same slice as `ffxu.dev.speed(n)` shows the previous frame's value.
- A 50 ms budget stopped its loop at 65 ms (the interpreter is polled every so many instructions).
- `BattleWinShortcut` and the StateOverlay still drain the shared `RequestResults()` themselves
  (older than this lane; this lane no longer does).
- A session copy silently truncates arrays past 64 entries; the array-detection scan is linear in the
  table's size.
- A request whose id cannot be read gets no reply, only a log line. A truncated request that keeps its
  id is read leniently (F20); a strict parse would be cleaner.
- The budget kill is pinned as hang-or-pass; no planted fault removes it. The plain-wait timeout of
  F21 has no red test (the frame cap comes first).
- A traceback places a lower frame only where the interpreter keeps a position for it. The call
  instruction's own source ref is internal to MoonSharp, so this is as far as the public API goes.
- Frame names are the interpreter's own (`inner (local)`, `<eval:2>`). The `(host)` and `(anonymous)`
  fallback names have no reachable instance today (every callback of the eval environment carries a
  Lua name) and no test.
- `EvalResume`'s throw on a tripped budget is a backstop that cannot be reached by a test.

no owner check: dev tool
