# B464 autobattle-editor: a profile manager and a live rule-flow editor for Smarter Autobattle

Owner request, build 206, Remastered. Read only its text; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16f/reports/2026-12-16_1029_nagi00_a/` (Calm Lands, a battle): "Also, from the window here
   we should have a way to open the profile browser and editor window(s). Like maybe a button [Editor] -> Profile
   manager (list, create, copy, export, delete, edit, etc). Then editing a profile brings up the editor. The editor
   should have an intuitive UI and ideally is able to draw a flowchart of how the rules evaluation that is updated
   live. (We should use a dependency or create a reusable component/lib/dep for this; it can be in C# and be exposed
   via lua hooks; should be highly performant). Absolute icing on the cake would be some kind of node-graph editor for
   constructing autobattle profiles." (The fold-mark part of this report is B460.)

## What is known

- Smarter Autobattle: B432 (`StreamingAssets/mods/smart-autobattle/`, `Runtime/Modding/SmartAutobattleSelfTest.cs`,
  `Interop/FfxGame.Battle.cs`), B411 results, lead fix 31e6a2dbd. Mod windows: `Runtime/Modding/ModWindows.cs`; the
  Lua API is at 33 on ffxu-dev (34-36 are taken by B436/B422/B457: take the next free number at merge time).
- Lua first, grow the API (RULES): the manager and editor live in the mod where they fit; the flowchart/graph view is
  a reusable C# UI component exposed to Lua.

## Do

1. A profile manager window opened from the Smarter Autobattle window: list, create, copy, rename, delete, export and
   import (files in the mod's sandbox), edit.
2. A profile editor with an intuitive form for rules (conditions → actions, order).
3. A reusable flowchart component (C#, exposed via the Lua API): draws a profile's rule evaluation as a flowchart and
   lights the path taken live during a battle. Zero per-frame allocations when idle; cheap when live (measure).
4. Stretch, if the above is solid: a node-graph editor that builds profiles by wiring nodes.
5. Tests that fail first for the profile file format, the manager operations and the graph layout.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SmartAutobattle|ModWindows|Modding|LuaApi|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Pictures with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/autobattle-editor`, developer saves only: the manager, the
  editor, and the live flowchart mid-battle. Cost in battle (main, mean + p99; GC bytes).
