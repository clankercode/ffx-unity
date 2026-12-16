# B473 mods-requests-2: notes on Anywhere saves that keep them, and a Capture Helper region window

Owner requests, builds 209/212, Remastered. Read only their text and screenshots; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16h/reports/2026-12-16_1423_hiku00/` (airship cabin): "For "Anywhere" saves, particularly quicksaves, it'd be really useful
   to have a field where I could add notes to mark particular saves. like this one (Q-173) is "before evrae w/ yuna in
   party". Quicksaves with notes like this should never be automatically cleaned up."
2. `.scratch/owner-2026-12-16h/reports/2026-12-16_1618_klyt00_a/` (Kilika Woods battle): "the arena helper should have an optional window (draggable)
   that I can enable which shows remaining fiends in the region to capture and how many we have so far."

## What is known

- 1: `Runtime/Saves/SaveLibrary.cs` (sidecar labels, `Rename` ~456, pinned quick saves are never rotated ~360-397),
  `Runtime/UI/AnywhereLoadView.cs` (Load / Keep as a save / Rename / Pin / Delete ~299). Rename and Pin exist; the
  request is a free-text note, shown in the list and details, and a note implies pinned.
- 2: `Assets/StreamingAssets/mods/capture-helper/` (Lua, API 32; B412/B452 capture count). Draggable mod windows exist
  (B409 report-drag, B422 grant-party-window, Airship Helper window B460). The region's arena list comes from the arena
  counts the mod already reads.

## Do

1. A "Note" action on Anywhere saves (and numbered saves if it fits): multi-line-safe single-line text, stored in the
   sidecar, shown under the name in the list and in the details pane, searchable by the list filter if there is one.
   Saving a note pins the save (rotation never drops it); clearing it leaves the pin as the player set it. Tests:
   note round-trip, rotation skips noted saves, old sidecars without notes still load.
2. Capture Helper: an optional, draggable window (setting on its Settings › Mods card, off by default) listing this
   region's arena fiends with captured/needed counts (e.g. "Ragora 3/10"), done ones dimmed; updates on capture; hides
   outside regions with arena fiends. Use the shared mod window API; position kept like other mod windows. If the mod
   API needs a new call, take the next free API number and document it in docs/modding.md.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Save|Anywhere|SaveLibrary|CaptureHelper|Modding|ModWindows|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|SafeScroll"`.
- One live picture of each, developer saves only, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mods-requests-2`.
