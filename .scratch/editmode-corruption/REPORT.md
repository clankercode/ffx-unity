ready b9b49470e

# B363 editmode-corruption

## Writer (managed, not native)
`ResumeControlTests.TheInputTurnStartsAsTheIdentity` (Tests/EditMode/ResumeControlTests.cs:20, lane B42) called
`typeof(GameInput).TypeInitializer.Invoke` mid-run (~test 3383). That swaps every `static readonly` array
(`KeyActions`, `PadActions`, `PressesSent`, `WithholdPending`, ...) for a new object, but Mono JIT code compiled
earlier keeps the old arrays' addresses baked in. The GC frees the old arrays and reuses their memory:
- reads: OptionsPanel rows got -1 actions → `GameInput.Index(-1)` hang, `ControlOf` `table[-1]` (UiWarmGlyphs);
- writes: `GameInput.Poll`'s `PressesSent[i]++` (GameInput.cs:875) and `WithholdPending[]` (187/816/818) wrote into
  whatever object lived there → SIGSEGV/SIGABRT with no managed error. GC-timing dependent, hence the passing bisect.
Proof (scratch test, since deleted): JIT code still read the old array after the re-run, and a WeakReference showed it
collected in GC round 0 (proof1.log, proof2.log). Native writes audited (with_game, buffer exports): already gated and
bounds-checked, no change needed.

## Fix (cbe22b919, tests only)
- B42's check now reads GameInput's static initialiser IL (TurnIdentity stored before Turn) instead of re-running it.
- `StaticTablesGuardTests.NoFfxuCodeRerunsAStaticConstructor`: IL census over all FFXU assemblies bans
  `Type.TypeInitializer` / `RuntimeHelpers.RunClassConstructor` (38196 methods, 0 hits; planted positive caught).
- `StaticTablesGuard` runs from `RealDataIsolation` after every test; fails the test that swaps any GameInput
  `static readonly` array or changes its fixed tables (self-test plants a change).

## Checks
- `tools/native.sh clippy` clean; `tools/native.sh test linux` 816/0/4 (no native change).
- `tools/unity.sh check` ok (before and after merging ffxu-dev 8345a3269).
- Filtered EditMode 76/76 before merge; 98/98 after (`StaticTablesGuardTests|ResumeControlTests|PcMenuTests|
  GameInput|BlitzSleep|KeyHint`).
- 3 full EditMode runs in a row on cbe22b919: 4169 total / 4131 passed / 0 failed / 38 skipped each
  (unity-EditMode.35weldMs, .Z73gvpMT, .TQDI52aI), no signals, ~48 s each.

## MessageViewBare flake (lead clue)
Run f7n1S272 never ran ResumeControlTests, so it is not this writer; 1440 B over 240 frames looks like a one-time
allocation, separate cause.

## Left in .scratch
`.scratch/editmode-corruption/`: proof1/2 logs, check1/2, filt1/2, full1-3, clippy, native-test logs, pid files.
`.scratch/unity-EditMode.*.xml` and `unity-CompileAll.log.*`. No players run, no boxes used.
