# B390 load-popup: load confirm as a popup under the cursor, double-click loads, a polished saves page

Owner request (2026-12-15, in chat, with a screenshot of the Classic book of "Load a save"): "when i click to load a
save, the list goes disabled (okay) and below the list the confirmation section appears. This is annoying because the
UI changes size and the stuff that was under your cursor moves. What i'd like is if a double click loaded the save.
An idea that comes to mind is that we could put up a little modal/dialog window positioned under the mouse so that
the cursor is centered on the 'load' button, so double clicking, or clicking multiple times in the same spot will load
a game fast, instead of needing another 1-2s to go click 'load'." Also: bigger screenshots for quicksaves/anywhere
saves; "the whole page could use a bit of TLC / polish. like the party can be in a table, with nicely formatted
metadata etc."; "the 'back' button should probably be like an [X] button in top right or something. right now it's
dual use for canceling a load and going back to prior menu."

The popup the owner sketched:

```
Load this save?                      <- heading
Unsaved progress will be lost.       <- smaller text, no wider than min(heading width, button row width)
[ Cancel ] [ Load ]                  <- button row (order may be reversed)
```

## What is known

- One class draws every saves page: `Runtime/UI/AnywhereLoadView.cs` (~980 lines). It serves the title screen's Load,
  the Esc menu's Saves page (`_menu`, prompt from `Ui.cs:958` `SaveRules.LoadPrompt`) and the save screen
  (`_saving`: "Overwrite this save?"). Delete and rename use the same confirm.
- Every confirm goes through `Ask(text, verb, action, acceptFirst)` (~l.774): it shows `_confirmation` under the list
  (the layout grows), disables the list, and on the Saves page hides the action bar and status line. `Accept`,
  `Cancel`, `Submit`, `Confirming`, `ConfirmAccepts`, `ConfirmVerb` and the key/pad zone code (`Zone`, `Highlight`,
  ~l.810-900) all read it. Self-tests and tests use them: `SavesMenuTests`, `SaveOrderTests`, `PcSettingsTests`,
  `DisplaySelfTest`, `LoadAnywhereTest`, `SavePagePreview`.
- The details panel (~l.745-770) is plain text lines: place, kind · date, play time + gil, then one line per party
  member ("Auron   S.Lv 2   HP 7,030/7,030"). Thumbnails: `_thumbnail` per row (~l.384) and `_picture` for the
  selected save (~l.745). Anywhere saves' pictures are drawn small.
- "Back" sits in the action bar (`_back`, ~l.137, `CloseOrCancel`): it cancels a confirm or leaves the page.
- Rules: the load must keep every refusal (`_loadReason`, damaged saves, `SaveRules.Refusal`); RULES "fix the class".

## Do

1. **Popup confirm, nothing moves.** Replace the under-list section with a small popup drawn over the page (the page
   keeps its size; the list dims and takes no input). Heading = the question ("Load this save?", "Overwrite this
   save?", "Delete this save?", the Saves page's own prompt split into heading + note), a smaller note line no wider
   than the heading or the button row (wrap it), and the button row. Use it for every confirm in this view (load,
   overwrite, delete, rename keeps its name box inside the popup).
   - **Mouse:** the popup opens so the pointer sits on the centre of its default button (Load for a load; Cancel for
     delete/overwrite as today), clamped inside the page/screen. So a click on Load then a click in the same spot
     loads.
   - **Double-click a row loads:** a double-click on a save row opens the load popup under the cursor with Load under
     it; one more click there loads (so double-click + click, or two double-clicks, both work). Where nothing can be
     lost (the title screen, or the prompt says there is no unsaved progress), a double-click loads at once with no
     popup. Guard against a stray click: the popup's buttons ignore the release of the click that opened it.
   - **Keyboard/pad:** the popup opens centred on the list with the default button focused; Left/Right/Tab move, C /
     Enter / pad A press, X / Esc / pad B cancel just the popup. All current keys keep working.
2. **[X] close, top right.** Remove "Back" from the action bar; put an [X] at the page's top-right corner that leaves
   the page. Esc / X / pad B / mouse-back: cancel the popup if one is open, else leave the page (as today).
3. **Bigger pictures** for Anywhere saves (quick saves and save-anywhere): in the rows and the details panel, as large
   as the layout allows without changing the page size (Classic book: keep or match). Keep the aspect ratio.
4. **Polish the details panel:** a header block (place as the title; kind · saved date; play time and gil as label /
   value pairs), the party as a table (columns: name, S.Lv, HP cur/max, and MP if the save has it; numbers right-
   aligned, aligned columns), empty and damaged states tidy. Same style as the other FFXU menus (B350 menu-chrome).
   Look at the action bar too (spacing, disabled look).
5. **The class:** every place this view is used (title Load, Esc › Saves, the save screen, the developer F12 save
   list if it shares code) gets the popup; list any other FFXU screen that adds a confirm under its content and moves
   the layout (e.g. settings resets, mods page, bug report) in the REPORT; fix those that share this code.
6. Tests that fail first: the page's size is the same with and without a confirm; the popup's default button centre
   is at the pointer (clamped at edges); a row double-click opens the popup (or loads at once when nothing is lost);
   Esc cancels the popup before leaving; [X] leaves; refusals still refuse.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SavesMenu|SaveOrder|PcSettings|AnywhereLoad|LoadAnywhere|Save"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/load-popup`, developer saves only: pictures of the title Load page,
  Esc › Saves (both books) and the save screen, each with and without the popup open, at 16:9 and 21:9 and UI scale 1
  and 2; one mouse run that double-clicks a row and clicks once more and reaches the loaded room; one keyboard run.
  Look at every picture yourself and say what it shows.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/load-popup tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Not this lane

- What a load does after it starts; the save file format; the Classic game's own save screens.

## Owner decisions

- 2026-12-15: on the title screen a double-click loads at once with no popup (nothing can be lost): keep it.
