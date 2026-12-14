land
reviewed head b9b49470e (review fix 6d9b84f8c on top)

# B363 editmode-corruption: review (Opus, medium)

## 1. The cause

The claimed writer explains every symptom in the brief:
- `ResumeControlTests.TheInputTurnStartsAsTheIdentity` (B42, since 2026-12-05) called
  `typeof(GameInput).TypeInitializer.Invoke`. The scratch proof (`.scratch/unity-EditMode.vSAsFXZr.xml`,
  `wvnUG0Zb.xml`) shows "field changed True, JIT still old True". It also shows the old `KeyActions`/`PressesSent`
  collected ("alive False") while code JIT-compiled earlier keeps reading the old address.
- Reads of reused memory give `KeyActions[i].Action == -1`. That is the Controls row hang (`Index(-1)` loops
  forever on a pad row) and the `table[-1]` in UiWarmGlyphs. Both UiWarmGlyphs tests fail because the static array
  stays bad between tests.
- Writes into reused memory (`PressesSent[i]++`, `WithholdPending[]` in `Poll`) corrupt other objects. That fits the
  segfault in an unrelated thread (audio) and the SIGABRT with no managed error. The timing depends on GC, which is
  why the order bisect passed and build 184 could pass.
- Test order fits too: ResumeControl sorts before TutorialMachines and UiWarmGlyphs.

### Census misses (other ways to the same fault)

- `GetConstructors(Static | NonPublic).Single().Invoke(null, null)` also re-runs the type initialiser, and the
  census did not see it (the call is `MethodBase::Invoke`). The tree has none today; the census and the new B42 IL
  test use `GetConstructors` only to read IL. This would cause the same fault, so the census now covers it (fix 1).
- `FieldInfo.SetValue` on a `static readonly`: the only `SetValue(null, ...)` calls in FFXU are
  `Application.quitting` (a Unity event field) and `MapView.Instance` (a property). Neither is init-only. Even if one
  were, the old object is still referenced from the field slot that JIT code reads (only the value changes), so it
  is not this fault class. The per-test guard would catch a swapped `GameInput` array anyway. No change.
- `Unsafe`/`unsafe`/`Marshal.Copy`: runtime `Marshal.Copy` calls copy native buffers into managed arrays that are
  sized to the length first (`FfxGame.CopyInto`, `Pickups`, `NameEntry`, `WindowX11`). No `Unsafe.*` and no
  `unsafe` blocks in FFXU. Nothing to add.
- Native: the lane's audit (`with_game` gates, bounds-checked buffer exports) was not repeated; not needed.

## 2. B42's check without re-running the constructor

The lane's IL test only checked that the first `stsfld Turn` comes after `stsfld TurnIdentity`. A later
`Turn = default` (compiled as `ldsflda Turn; initobj`), a second store, or `Turn` set from something else would
still pass. That breaks what B42 needed (the input turn starts as the identity). Fixed (fix 1): `Turn` must be
touched exactly once in the initialiser, by `stsfld`, straight after `ldsfld TurnIdentity`, after `TurnIdentity`
is stored. Planted good and bad static constructors test the check itself.

Robustness: this is the shape C# emits for a field initialiser `X = Y` (`ldsfld Y; stsfld X`). A compiler that
reordered or inlined that would trip the test as a false alarm. It would not pass silently. That is the safe way to
fail. The cctor is the only place GameInput sets `Turn` at type start-up; run-time resets
(`CameraModes`) are separate and already tested.

## 3. StaticTablesGuard cost and allocations

- Per test: about 7 `FieldInfo.GetValue` calls, a reference compare each, and `Array.GetValue` over about 60
  entries (it boxes). That is microseconds. The full run took 48.7 s, the same as the lane's three runs before
  this review (~48 s each).
- Allocations: it runs in the outer `IOuterUnityTestAction.AfterTest`, after the test body and its `[TearDown]`.
  Every 0 B test (MessageViewBare and friends) measures inside its own body, so the guard's boxing can't reach
  their numbers.
- Blame: `Check` fails the test that ran just before it, and re-arms, so only that test fails. The message names
  the field and index. A test that swaps and then restores within its own body would not be seen, but the census
  covers that by banning the call.

## Fixes

1. `6d9b84f8c lane(editmode-corruption): review: census sees ctor Invoke, Turn check` (tests only).
   - Census: a method that both looks up a constructor (`Type.GetConstructor(s)`) and calls `MethodBase.Invoke` is
     a hit. A second planted method (`PlantedConstructorInvokeNeverRun`) proves it. 38,333 methods in 14
     assemblies: 0 hits.
   - B42 check: `TurnStartProblem` plus the new `TheTurnCheckCatchesALaterOverwrite`.
   - Fail before the fix: with the old logic put back in a scratch copy, `StaticTablesGuard` ran 6 tests, 4 passed
     and 2 failed (`TheCensusFindsAPlantedCall`, `TheTurnCheckCatchesALaterOverwrite`;
     `.scratch/unity-EditMode.qeYQUX2v.xml`). After the fix all pass.

## Checks

- `tools/unity.sh check`: FFXU compile ok (`rv-check1.log`).
- `tools/unity.sh test EditMode "StaticTablesGuard|ResumeControl|PcMenu|GameInput|MessageView"`: 108/108
  (`.scratch/unity-EditMode.GaBDVUF6.xml`).
- Full `tools/unity.sh test EditMode` on 6d9b84f8c: 4192 total, 4154 passed, 0 failed, 38 skipped, exit 0, no
  signals, 48.7 s (`.scratch/unity-EditMode.YHg8nYRI.xml`, `rv-full.log`).
- No native change, so the native checks were skipped.

## Follow-ups (not blocking)

- The guard watches only `GameInput`. The census is what protects every other type. Widen the guard only if
  another table of the same kind appears.
- The MessageViewBare 1440 B flake (run f7n1S272) is a separate cause, as the report says. It belongs to its own
  lane.
