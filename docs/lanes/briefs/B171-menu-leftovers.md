# B171 menu-leftovers: the Triangle menu's open follow-ups

The Triangle menu pages (B150 party-picker, B151-B153, B162 status-page) landed with follow-ups that the build
README lists under Known. Fix them as classes across every page, not one page each. Read `docs/lanes/RULES.md` first,
then `docs/lanes/BACKLOG.md` › "Triangle menu pages" and the reviews in `.scratch/landed/party-picker/REVIEW.md`,
`.scratch/landed/status-page/REVIEW.md` and the abilities page's notes in BACKLOG.

## Do

1. **The member strip's cost.** The B150 strip costs 2.43 ms mean / 3.45 ms p99 of main-thread work on member
   pages. Find where it goes (posed 3D portraits, outline, UI Toolkit rebuilds) and cut what is waste:
   - don't re-pose or re-render members that didn't change;
   - don't rebuild elements every frame.
   Measure main-thread work (minus waits), render thread and GPU, mean and p95/p99, before and after, on 2 pages.
2. **The first open's 26 ms frame**, once per session: RT allocation, pipeline warm-up and the first UI Toolkit
   display. Move the work off the open frame: pre-warm behind the load or the first field frame, spread over frames,
   or allocate lazily off-screen. No new hitch elsewhere: measure the boot and the first room too.
3. **Lists longer than their window scroll.** The aeon target list stops at five. Check every list FFXU draws on the
   Triangle pages (targets, items, abilities, equipment, overdrive modes, the party picker) for the same limit. Give
   them one shared windowing: cursor, wheel, pad and mouse, as the other FFXU lists do.
4. **Member names on a Western save under `--language=jp`** decode through the JP character set in every menu
   (`UiText.Member`). Find what the game itself does with that pair (names are stored in the save's own encoding;
   check the game's decode path in ffx-rust or upstream). Make FFXU match in every menu that shows a name. If the game
   shows them garbled too, say so and leave it.

## Saves

Developer saves only (`--devsave=N`). Pick saves with aeons past five for item 3 (say which), and a Western save for
item 4.

## Checks

- `tools/unity.sh check`.
- `tools/unity.sh test EditMode "FieldMenu|PartyPicker|StatusPage|OverdrivePage|ItemsPage|AbilitiesPage|UiText|Formation"`
  (adjust to the classes you touch), with new tests for the windowing and the name decode.
- Native checks only if you touch native.
- Live on x-boss: open each page, scroll the long lists with keys, wheel and pad, and capture the first-open frame.
- x-left: pictures in both looks at 16:9 and 4:3, and the cost runs (`--exclusive`, ≤300 s each).
- `tools/xleft.sh sweep 7 15 27` exact.

## When done

Write `.scratch/menu-leftovers/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`). Include:
- each item's cause and fix, with the before/after numbers;
- the lists checked;
- the files changed and the tests run;
- the owner-check text.
