# B392 aeons-page-ux: aeon models always ready, one Back leaves, every action by pad, keys or mouse

Owner reports, build 193/194, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves (none were copied):

1. `.scratch/owner-2026-12-15c/reports/2026-12-15_1724_kino09/`: navigating quickly, "each aeon is not drawn for a frame (and their letter is shown instead) ...
   we should preload all the aeons' models ... we should never show a letter in their place."
2. `.scratch/owner-2026-12-15c/reports/2026-12-15_1727_kino09/`: "always have them loaded from when the game first starts up I mean."
3. `.scratch/owner-2026-12-15c/reports/2026-12-15_1727_kino09_2/`: "when on the aeons page, you need to press back or click back twice to leave, but there's
   no associated UI change. If nothing useful can be done in that intermediate state, we should just fully back out".
4. `.scratch/owner-2026-12-15c/reports/2026-12-15_1728_kino09/` and `.scratch/owner-2026-12-15c/reports/2026-12-15_1730_kino09/`: a path onto Yojimbo's abilities (Back once to the tabs,
   Left/Right, Confirm) where arrows do nothing; the owner then said they misread how the menu works, "we can definitely
   improve the UX of the aeons menu in any case."
5. `.scratch/owner-2026-12-15c/reports/2026-12-15_1730_kino09_2/`: "everything [must be] navigable via controller/keyboard/mouse (so the player can use one of
   those exclusively and get anywhere / do anything)."

## What is known

- `Runtime/UI/FieldMenu/AeonsPage.cs` (B211 aeon-pages, B246+ aeon preview), the menu model stages (B252 menu-models),
  the placeholder letter while a model loads.

## Do

1. **Models ready:** load every aeon's menu model (and textures) once at start-up in the background, kept resident
   (measure the memory and boot cost; say it). Never draw the letter for an aeon once loaded; the letter only if the
   load failed.
2. **Back:** trace the page's focus states against the game's own menu state. Any FFXU state with nothing useful to
   do (no visible change) is skipped: one Back leaves. Keep the game's state in step (tap the game's cancel as many
   times as it needs).
3. **Yojimbo / no abilities:** where an aeon can't learn abilities, the page says so in place of an empty list, and
   the tab is still reachable and leaves cleanly.
4. **Every action by each device alone:** census the page (tabs, list, abilities, teach, stats, back) for pad-only,
   keyboard-only and mouse-only; fix gaps; list them in the REPORT.
5. Tests that fail first (one-Back, letter never shown after preload, the census table).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "AeonsPage|FieldMenu|MenuModel|Aeon"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/aeons-page-ux`, developer saves with several aeons and Yojimbo:
  fast scrolling (0 letter frames), one Back leaves, pad/keys/mouse runs; pictures both looks. Sweep 7 15 27 exact.
