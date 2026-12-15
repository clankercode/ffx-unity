# B378 tick-closures: per-frame methods that allocate a closure on every call

Follow-up from B377 maproom-alloc (BACKLOG, 6e8550f63). The C# compiler makes a method's closure object when the
method is entered if a lambda in it captures a parameter or a local declared at the top, even when the lambda only
runs on a few calls. B377 fixed this in `MapView.LoadRoom` (64 B a frame in every room).

## What is known

- `Runtime/Saves/AutosaveKeeper.cs` `Tick(bool classic, double now)` (line 65) ends with
  `_copy = Task.Run(() => _library.CopyAutosaveOnce(classic));`. The lambda captures the parameter `classic`, so
  `Tick` should allocate its closure on every call while autosave copying is on, even on the early returns. Read in
  code, not measured.

## Do

1. A test that fails first: `AutosaveKeeper.Tick`'s steady path (no change to copy) allocates 0 B, measured with
   `Allocations.LeastBytes` (see `AllocationWindowsRuleTests`, `MapViewLoadRoomTests` for the pattern).
2. Fix it the way B377 did (the work in a small object or a method that takes its inputs, made only when a copy
   starts).
3. Census the class: every per-frame or per-update method in `Runtime/` (names like `Tick`, `Update`, `LateUpdate`,
   `OnGUI`, `Sync`, `Step`, `Frame`) that holds a lambda capturing a parameter or a top-level local. List each one
   you find with file:line and whether it runs per frame. Fix those that run per frame, each with a failing-first
   allocation test where it can be called from a test; list the rest with why they are fine (runs once, captures
   only `this` or nothing, static lambda).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Autosave|Alloc|<the classes you touch>"`.
- No player run needed unless you change behaviour.

## Not this lane

- Allocations that are not closures; anything outside `Runtime/`.
