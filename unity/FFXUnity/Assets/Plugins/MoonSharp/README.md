# MoonSharp (vendored)

MoonSharp 2.0.0.0, the Lua interpreter that runs FFXU's Lua mods (lane B62; docs/modding.md).

- Source: https://github.com/moonsharp-devs/moonsharp, tag `v2.0.0.0`, `src/MoonSharp.Interpreter`
  (the interpreter only: no debuggers, REPL tools or tests). The NuGet package `MoonSharp` 2.0.0 is the same release.
- Licence: BSD 3-Clause, `LICENSE.txt` beside this file (copyright Marco Mastropaolo; parts of the string library from
  KopiLua, copyright LoDC). Listed in THIRD-PARTY-NOTICES.md.
- Built as its own assembly (`MoonSharp.Interpreter.asmdef`, no Unity references); C# compiled against .NET Standard 2.1.

FFXU's changes, each marked `FFXU patch (lane B62)`, `(lane B91)`, `(lane B596)` or `(lane B599)` in the source:

1. `Platforms/PlatformAutoDetector.cs`: Unity 6 counts as Unity (`UNITY_5_3_OR_NEWER`; the original checks `UNITY_5`
   and otherwise scans every type of every loaded assembly), and the default script loader refuses files (mods load
   their scripts through FFXU's own sandboxed `require`).
2. `Script.cs`: a debugger without the byte-code capability is not sent the whole byte code as text on each load
   (FFXU's per-call time budget is a debugger hook).
3. `ScriptOptions.cs`, `Script.cs`, `Errors/ScriptRuntimeException.cs`, `CoreLib/ErrorHandlingModule.cs`,
   `CoreLib/CoroutineModule.cs`, `Execution/VM/Processor/Processor.cs`,
   `Execution/VM/Processor/Processor_InstructionLoop.cs`, `Interop/LuaStateInterop/LuaBase.cs`,
   `CoreLib/StringLib/KopiLua_StrLib.cs`: optional `MaxStringLength` cap, `NativeStepCheck` budget hook (pattern
   matching, large `..` concatenations and `LuaLBuffer` writes), `MaxCallDepth` CLR-to-Lua re-entry cap, and
   `Uncatchable` propagation past `pcall`/`xpcall`/`coroutine.resume` so native operations and re-entrant callbacks
   respect the sandbox limits.
4. `CoreLib/StringModule.cs`: `string.byte` gives 255 for the byte 255 (the original gave 63, `?`), so `string.byte` and
   `string.char` round-trip 0 to 255.
5. `DataTypes/DynValue.cs`: `SetNumber`, so the host can rewrite a number it keeps in a table (the leader's position,
   every update) without allocating a new value. `CoreLib/MetaTableModule.cs`, `CoreLib/TableIteratorsModule.cs`:
   `rawget` and `next` give a read-only copy of a number, as indexing does, so no script holds the one that changes.
