land with follow-ups
reviewed head 96ceed4e0385823094c7f88733bd1aa02513c34e

# B537 arena-region-counts — review

No fix commits. The lane holds up on all five review points; the items below are follow-ups, not blockers.

## 1. One progress rule — pass

One function backs every surface: `ModState.AreaCompletion` (done = fiends at
`CaptureMax` 10, unknown = captures ≤ 0, creations rows ≥104 count the beaten
flag and are never unknown), exposed as API 52 `ffxu.area_completion`.
Regions cards, Creations cards, the dimmed/done state (`muted` from
`done>=total>0` in Lua `group_row`) and the field counter all call it; no
shipped mod calls `area_progress` (the game rule, kept as documented API 13)
any more. Completionist has no per-region arena count (global seen/maxed/
beaten only; its "regions" are NavMap destinations), so its condition was not
met — but note `ModHost.Api49.cs` carries a parallel `count>=10` tally over
raw save bytes (follow-up 3).

Owner cases are fixtures: Macalania 8@10 + 9 + 8 → badge "8/10", not muted;
Stolen Fayth Cavern 6/9 not muted; Calm Lands 4/9 with "2 unknown"; 7/7 muted;
0-known 0/5 with "5 unknown". "Every fiend at 10 but some unknown" is
unsatisfiable by definition (unknown ⇒ 0 ⇒ not done) except the creations
mix, which is handled. Counts over 10 satisfy `>= CaptureMax` by reading —
correct, but no explicit >10 test exists (follow-up 1).

## 2. Area names 11/13/14 — pass

Not a hand-made table. `arena_names.rs` derives them from the game's own
text: the keeper grid's conditional cells (shown once an area unlocks — the
only place the game names areas with no keeper page), bound to areas through
a census of the game's rooms/places (btl.bin encounters → majority arena;
event-script entrances → save-screen place names); the census place name is
the fallback. Zero name literals in Rust/C#/Lua (grep); the only hard-coded
form is the structural "Area N" fallback in Lua when a name is absent.
The native test contracts all 8 shipped languages (en,jp,fr,de,es,it,kr,ch):
unnamed == {11,13,14}, each name is a grid cell or census place, distinct,
majority of its rooms lie in its place; it passed in my native run.
English live names: Mt. Gagazet (11), Inside Sin (13), Omega Dungeon (14 —
the grid's own wording, not the owner's "Omega Ruins"; owner check below).

## 3. Cards layout (ModWindows.FitRoomItems) — pass, with follow-ups

Shipped `cards` users are arena-helper, mix-tracker and save-editor only.

- arena-helper (resizable, sized): fills the panel under the tabs at any
  size, scrolls inside, ≥3 whole rows above unfolded fiends.
- `max_height` stays a ceiling: RenderCards writes `style.maxHeight`
  (min(mod cap, 52% of layer)) and UI Toolkit clamps the fitted height, so
  mix-tracker's 124/104/195 caps and save-editor's caps survive fitting.
- mix-tracker (non-resizable, `max_height` window): capped body scrolls,
  fitted lists share the room by level — pre-existing List logic.
- save-editor (non-resizable, no window `max_height`): plain body →
  `BodyScrollOf` null → fit is a no-op, old behaviour retained. Its
  two-cards blitzball window is in different views, likewise unaffected.
- Cards next to a List: no shipped instance. Esc › Mods page uses C#
  `ModsPage`/`PcMenuModCard`, not ModWindows cards items → unaffected.
  Completionist's pc_menu window uses `list`, not cards.

The "2 px short, bound 8" test bounds the class in both directions:
lane fail-first +178 px (old fixed cap as ceiling) and my plant −235 px.
I planted the regression (Cards removed from `IsRoomItem`):
`ArenaHelperTheCardsListFillsThePanelBelowTheTabs` failed with gap −235.0f
(fixed cap would pass the old shape the other way too — the range catches
both). Plant reverted, never committed.

Per-tick: `FitRoomItems` runs every tick for shown windows with a room item
(pre-existing for List/Flow) — reads previous-frame layout, writes `style`
only when the value moves >0.5, so no relayout churn when unchanged. One
possible per-call closure (`bool Fitted(int i)`) is unmeasured
(follow-up 4).

## 4. API 52 — pass

Versioned (`CurrentApi` 52, gate `Api >= 52`, API-51 nil test), documented
in docs/modding.md (§API 52, the `area_names` all-thirteen-areas note, the
Checks entry) and changelogged in the `CurrentApi` comment like prior bumps.
Read-only (139-row scan, no allocation) — inside the Lua budget by
construction.

## 5. B523 flake — untouched, reported

In-filter run: FAIL at 68.0 ms (< 50 ms assert). Rerun alone #1: FAIL at
538.4 ms (cold-start outlier). Rerun alone #2: PASS. Same pattern as the
lane's 59.6 fail / 46.3 pass. Not loosened; owned by B557.

## Checks (this review, head 96ceed4e0, ffxu-dev ff435dbfc ancestor — no merge needed)

- `tools/unity.sh check` → CHECK:0 "FFXU compile ok" (review-check.log).
- Filter: `python3 -I tools/check-test-filter.py --base ffxu-dev "ArenaHelper|ArenaRegion|CaptureHelper|CaptureFloat|AbilitiesUnlearn|Completion|Modding|AllocationWindowsRuleTests|UiOrderTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|MixTracker|SaveEditor|ModActionsView"` → FILTER:0 (review-filter.log).
- Native clippy `tools/native.sh clippy` → CLIPPY:0 (review-clippy.log).
- Native tests `tools/native.sh test` → passed=1148 failed=0 skipped=4;
  all 8 arena_names tests ok, incl. the 8-language name contract
  (review-native.log).
- EditMode filter (same filter) → total=691 passed=689 failed=1 skipped=1
  (XML .scratch/unity-EditMode.rsknu6cM.xml); sole failure B523 68.0 ms
  (point 5 above). `ArenaHelperTheCardsListFillsThePanelBelowTheTabs`
  passes unplanted; fails planted at gap −235.0f (review-plant.log).
- Build: `tools/unity.sh build linux64` → BUILD:0, commit 96ceed4e
  (review-build.log). x-left sync ok (review-sync.log).
- Live (x-left, devsave 82 only, FFXU_XLEFT_DIR=/data/shared/ffxu-runs/review-arena-region-counts):
  - counter PASS exit 0: 'Calm Lands' at start, 'Mi'ihen Highroad'
    0/8 · 8 unknown at map 116, hidden at agency and Monster Arena
    (20261218-200432-2032628.log).
  - window PASS exit 0: Regions at 260x420 6/13 whole, list 2 px short of
    the panel's content bottom; at 380x820 13/13 whole; scrolled end shows
    'Omega Dungeon' whole, 0 left; census names Mt. Gagazet / Inside Sin /
    Omega Dungeon present; species 14/14, creations 3/3 at 380x820
    (20261218-200511-2054865.log).
  - Other-mod live check not run: mix-tracker needs devsave 58 + a battle
    and save-editor needs devsave 108, both outside the "82 only" limit.
    Their EditMode tests are in the filter above and passed.
  - Run folders cleaned afterwards (`xleft.sh clean`, 451M emptied).

Logs: .scratch/arena-region-counts/review-*.log (+ review-live.log).

## Follow-ups

1. Add an explicit over-max (11/10) fixture to the AreaCompletion test —
   code is right by reading (`>= CaptureMax`), currently untested.
2. Layout-fit proof for the non-arena cards mods (mix-tracker two-list and
   capped windows, save-editor lists) rests on their own EditMode tests,
   not on a FitRoomItems layout assertion.
3. Completionist's Api49 `count>=10` tally is a parallel copy of the maxed
   rule over raw save bytes (different data, global display) — consider
   routing it through the one rule if it ever becomes per-region.
4. Measure `FitRoomItems` per-tick allocation (possible `Fitted` closure);
   the allocation rule tests scan test code only.
5. `ArenaHelperSelfTest` does not use `SelfTestSteps.Start` (class-wide
   pre-existing pattern, not introduced here).

## Owner check

In a build: open Arena Helper › Regions at the default size and at
380x820 — the list should fill the panel under the tabs and scroll inside
it; confirm a partly-done region (e.g. Macalania with fiends at 9 and 8)
shows its true fraction and is not dimmed, unknown fiends show as
"N unknown", and the last three regions read Mt. Gagazet, Inside Sin and
Omega Dungeon (the game's grid wording for area 14). Also glance at the
mix-tracker and save-editor lists — their heights should be unchanged.
