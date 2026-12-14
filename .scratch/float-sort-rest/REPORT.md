ready 75dbf6ca0

B315: `9b66dac9e` (the sorts), `75dbf6ca0` (the total at exit).

**Sites.** Ten, all in `FFXU.Runtime`, so `FloatSort` stays `internal`. Under `Assets/FFXU/Runtime/`:
`Look/Fire/FireDetector.cs:885`; `Effects/ClothFallback.cs:720`; `Look/ModelDetail/HighDetailClothRetarget.cs:921`;
`FrameStats.cs:50`; `Debug/FrameTimeRing.cs:308`; `Look/Flora/PathRelief.cs:195`; `Look/Foliage/FoliageRules.cs:251`;
`Look/ModelDetail/LoopSubdivider.cs:884`; `UI/SphereGrid/SphereGridRegions.cs:410,411,423`. Left on Mono sorts:
three allow-listed bench or self-check sorts, the self-tests, int and double sorts.

**Hook.** `Application.quitting`, subscribed once from `EffectDrawView`'s static constructor when the flag is on
(`EffectDrawView.Verify.cs:32,43-50`): every orderly exit passes through it (a self-test's finish, a window's
close, the PC menu's quit), while `Dispose` runs only at quit and a self-test hook would miss the other two. The
line is the every-120 line plus ` at the end of the run`, with 0 when nothing was verified. A killed player logs
nothing.

**Same results.** Bit for bit when the input has no `-0`. With `-0` and `+0` both present the zero picked may have
the other sign: Mono's own sorts fix no order for the two. Same number; no caller reads a zero's sign. `FloatSort`
is as B312 wrote it.

**Commands and results.**
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "FloatSort|FireDetector|ClothFallback|EffectAlloc|EffectDraw|Fire"`: 163 tests, 162
  passed, 0 failed, 1 older skip. 13 new tests.
- `python3 -I .scratch/float-sort-rest/tools/mutations.py`: 18 mutations (`mutations.txt`). Ten reverted sorts
  fail `FloatSortGuardTests.EveryRuntimeFloatSortGoesThroughFloatSort` (FireDetector's and FrameStats' also their
  0-byte tests); five hook changes each fail a named `EffectDrawVerifyTests` test; two guard changes fail its rule
  test. The 18th, the static constructor's call, passes EditMode, so it was checked live (A).
- Live on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/float-sort-rest`), after `tools/unity.sh build linux64`
  and `tools/xleft.sh --host x-left sync`:
  `tools/xleft.sh --host x-left run --headless --timeout 300 -- --selftest-effects-battle --devsave=7 --fx-verify
  --language=en --assume-focus`. Exit 0, `ffx selftest effects: PASS`, one `ffx fx-verify:` line:
  `ffx fx-verify: 62 captures, 7 blended starts, 0 mismatches (last: 4 draws, 728 vertices) at the end of the run`.
  A (no hook call): PASS, no `ffx fx-verify:` line. `--selftest-display --no-game --fx-verify`: the
  `0 captures, 0 blended starts, 0 mismatches` line, once. `tools/xleft.sh --host x-left clean --all`, then
  `--host x-boss clean`: nothing left on either box.

**Known; for the next lane.** Nothing is known not to work.
- The guard reads text: a float sorted through a name its file does not declare is not seen.
- `ClothFallbackTests`' two timing tests fail on a loaded machine (run 2 of 7).
- The lane's build-lock waits (35 jobs) are in the main tree's `.scratch/build-waits/float-sort-rest.md`.
