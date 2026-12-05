# Lane B62 `lua-mods`: Lua mods with live reload, first slice

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An Opus lane.

## Why

REQUIREMENTS.md: "Must support pluggable architecture". The owner's answer (REQUIREMENTS.md, question 8): "We do
want to support mods in general ... It would probably be most convenient if we could support lua mods or something
like that which allows live reloading." The design settled it: `docs/superpowers/specs/2026-12-03-ffx-unity-design.md`
section 11.0 (Lua mods, the main mod API) and 11.2 (content packs). Nothing of it exists yet. This lane builds the
first slice: a working mod loader, a small sandboxed API, live reload, and two sample mods that prove it.

## What to build

1. **The Lua engine.** MoonSharp (pure C#, MIT) is the design's pick: it runs on Mono and IL2CPP and needs no
   native library. Check its licence file and the version's compatibility with Unity 6.3 and .NET Standard 2.1
   before adding it. Vendor it as a DLL or source under `Assets/Plugins/MoonSharp/` with its `LICENSE` beside it
   (no GPL/LGPL anywhere; record the licence in `docs/` where the other third-party notices are). If MoonSharp fails
   a hard check, say why in the report and pick the next MIT/BSD option (for example NLua needs a native Lua: say
   what that costs).
2. **Mods on disk.** A mod is a folder in `<data>/mods/` (`Paths.Data`, the same data folder FFXU already uses) with
   `mod.toml` (id, name, version, `api` version, `entry` script, `enabled`) and Lua scripts. Load order by id, an
   enabled list kept in the user settings. A broken `mod.toml` or script disables only that mod, with the error
   shown (see 5).
3. **A sandboxed API, version 1.** No file, OS, process or network access from Lua; no `load` of bytecode; a time
   budget per call (MoonSharp's instruction limit or a watchdog) so a runaway loop can't hang a frame. The first
   surface, kept small and read-mostly:
   - `ffxu.state`: read-only views of what FFXU already decodes: the map id and name, the game speed, the party
     (names, HP/MP), whether a battle, a movie or a menu is on, the leader's position;
   - `ffxu.on(event, fn)`: `update` (each game update the host sees), `frame` (each drawn frame, with a cost cap),
     `map_loaded`, `battle_start`, `battle_end`, `menu_opened`;
   - `ffxu.ui`: one overlay panel per mod (a title and text lines, placed by FFXU, hidden with the other overlays),
     and a toast (the same pickup toast style);
   - `ffxu.request`: only what the F12 panel and the operations menu can already ask for: game speed, pause, quick
     save. No writes to game memory in this slice;
   - `ffxu.log`: to the player log, prefixed with the mod id;
   - `ffxu.settings`: a mod's own TOML settings, read at load.
   Write the API down in `docs/modding.md` (what each call does, its version, an example), and keep the C# side in
   its own assembly or folder (`Runtime/Modding/`) so the core doesn't depend on it.
4. **Live reload.** A changed script or `mod.toml` reloads that mod at the next frame, without restarting the game
   and without touching other mods: its handlers and panel go away, its state is rebuilt. Use a file watcher with a
   poll fallback (Linux inotify limits), debounce saves, never reload mid-call.
5. **A Mods page.** Settings gets a Mods page listing each mod (name, version, on/off, its last error), with a
   Reload button. A mod's error also shows once in a small toast. Follow the existing `OptionsPanel` pattern; other
   lanes are editing other pages of it right now (see below), so add your page in its own block and merge carefully.
6. **Two sample mods** under `samples/mods/` in the repo (not shipped into the data folder automatically):
   `hello-ffxu` (an overlay panel with the map name, the party's HP, the game speed, updating live) and
   `battle-log` (a toast on battle start and end with the battle's length). Each is a few dozen lines.
7. **Off switch.** `--no-mods` and a Settings toggle turn the whole loader off. The sweep and every self-test run
   with mods off unless a test asks for them.

## Checks

- EditMode tests: `mod.toml` parsing (good, missing fields, wrong api version), the sandbox (each blocked library
  really is absent; a `while true do end` is stopped within its budget), event dispatch order, reload replaces
  handlers and does not leak them, a mod's error disables only that mod.
- A self-test `--selftest-mods` that loads the two samples from a temporary mods folder, sees `hello-ffxu`'s panel
  update across two game updates on developer save 7, edits the script on disk, and sees the reload take effect
  within a second; and a battle (save 7, `--battle=8,0,4`) that fires `battle-log`'s start and end.
- Cost with both samples on: main-thread work per frame (minus waits) and allocations, on x-left, against mods off.
  Budget 0.1 ms; say what costs if it's more.
- The 3-save sweep (7, 15, 27) stays exact with mods off.
- Gates: `tools/unity.sh check`, `tools/unity.sh test` (0 failed), `python3 -I tools/check-privacy.py`.

## Files you own

- New: `Runtime/Modding/` (loader, sandbox, API, watcher, Mods page view), its tests and self-test,
  `Assets/Plugins/MoonSharp/` (or wherever the engine goes), `docs/modding.md`, `samples/mods/`.
- `UserSettings.cs`: the enabled list and the on/off switch.
- `OptionsPanel.cs`: one new page, in its own block.
- `Boot.cs` or `GameHost.cs`: only the hooks that start the loader and raise the events, if nothing existing fits.

Other lanes now: background-power (Opus; `UserSettings`, an `OptionsPanel` Display row, `GameHost` focus),
battle-cameras (Opus; `BattleHudView.cs`, an `OptionsPanel` Battle row), debug-launcher (Opus; `FfxuKeys.cs`,
`Runtime/Debug/`), ui-small (agy; `OptionsPanel` Graphics row), intro-fire (agy), the sphere-grid and flora reviews.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Write `.scratch/lua-mods/REPORT.md` in the worktree: the engine and its licence, the API as built, how the sandbox
and the time budget work, what reload does and doesn't keep, the checks with their numbers, the cost, and what the
next slice should add (game-memory reads, more requests, content packs per section 11.2, hooks). Commit on
`lane/lua-mods`.
