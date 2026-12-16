land with follow-ups b352fe97e

Review B473 mods-requests-2 (glm-5.4, high, review-and-fix), 2026-12-17. Branch `lane/mods-requests-2`, worktree
`/data/projects/ffx-unity-wt/mods-requests-2`. The lane's head was `da5590a83` (report `4eba269af`): notes on saves
(part 1) and the Capture helper's region window with mod API 41 (part 2). `b352fe97e` is the last code commit; this
file is the commit after it.

## Commits on top of the lane

- `48081904b` merge ffxu-dev at `8791cb8cc` (the prompt's merge): capture-helper `mod.toml` 1.4.0 with `api = 41`,
  `main.lua` keeps B478's last-word capture and this lane's *Region window* setting, `CurrentApi = 41`.
- `1ac0d6d18` the region window's [x] turns its setting off (finding 1)
- `95f070635` CleanNote drops a dead branch (finding 2)
- `f29323a4a` the list's note label is tested for rich text (finding 3)
- `b352fe97e` merge ffxu-dev again at `cfb459d24`: lane B483 (walk-model-mod, API 38) landed during the review.

  Conflicts, each side kept: `ModEvent` and its names take `leader_changed` (38) before `arena_region_changed` (41)
  (the gates are thresholds on the event's place, so an older API's event has to come first); `FirstApi38Event` and
  `FirstApi41Event`, both gates (the newest first) and both `Stop` calls; `CurrentApi` stays 41; `docs/modding.md`
  lists API 38 then 40 then 41.

## Findings

1. **The region window's [x] did not turn its setting off.** This was the prompt's check "[x] closes it and the
   setting reflects that". The lane's [x] closed the window for the room only (`closed_in`): the next room brought it
   back, and Settings › Mods still said *Region window* On while nothing showed.
   - Fix: a new API 41 window field, `close_setting = "key"`. A click on the [x] turns one of the mod's own On/Off
     settings off through the path the Mods card uses (the value is saved to `mod-settings/<id>.toml`, `ffxu.settings`
     follows, the setting's `on_change` runs), then `on_close` runs. `region.lua` passes `close_setting = "window"`
     and drops `closed_in`. The window now stays away over a capture, the next room and the next start, and comes back
     when the setting is turned on again. That is a behaviour change from the lane's: the window no longer returns by
     itself in the next room.
   - Why a window field and not a Lua setter: `ffxu.set_setting` called from Lua would run the setting's `on_change`
     inside that Lua call, and `ModBudget` is not a stack (a second `Begin` overwrites, an `End` switches the first
     call's budget off; the comment at `ModHost.ReadOnly` says so). From the [x]'s own C# path the two calls run one
     after the other.
   - Rules: the key's shape is checked when the window is made (`IsSafeSettingKey`); it needs a [x] (`closable = true`
     on a window with a title that is not bare, else refused when the window is made); a mod at API 40 or lower that
     passes it gets the window it always had; a key that is not one of the mod's On/Off settings when the player
     clicks closes the window, changes nothing and is said in the log (the mod is not stopped).
   - Tests, 3 in `ModdingApi41Tests.cs`: a real click on the view's [x] of the bundled Capture helper (the setting is
     Off, saved as `window = false`, the window stays away over `captures_changed`, two region changes and an update,
     and after a reload without the mod's hand-written `settings.toml`; Settings › Mods turns it back with its rows);
     the field's refusals and the logged late mistake; a mod at API 40.
   - Docs: `docs/modding.md` (the API 35 window table, the API 41 section, the Capture helper paragraph) and
     `region.lua`'s header.
   - Per-frame cost is unchanged: still no update or frame handler, strings are built per event, and a draw with the
     same counts makes nothing (`key == drawn`).
2. **`CleanNote` had a dead branch** (nit). It drops both halves of an emoji in its loop, so a high surrogate could
   never sit at the cut: the branch that guarded against it and its comment were dead, and the summary did not say
   that emoji go. The cut is plain now. Three assertions pin it (a cut after a space, an emoji that goes, a cut just
   after one).
3. **The list's note label was not asserted for rich text** (nit). The details' label was; the row's is now too.
   Both are `Ui.Label` (rich text off), so a note cannot inject a tag into the list.

## The prompt's checks

- **Save notes: clean.** One line (`CleanNote`: breaks, tabs and blanks become one space, control characters go, 120
  letters at most). The note is in the sidecar only (`SetNote` never writes the game's save file). Sidecars without a
  note load. `Pinned => kept || Note.Length != 0`: rotation never drops a noted quick save, and clearing the note lets
  it rotate again unless it was pinned by hand. Rename, a hand pin and Keep as a save keep the note; a delete drops
  the sidecar with it. Keyboard, pad and mouse reach the Note action
  (`TheControlsReachTheNoteActionAndANotedSaveCannotBeUnpinned`). `SaveNoteTests` is 12 tests.
- **Region window:** off by default (`default = false`), draggable with its place remembered, `show = "field"` so
  battle and menus hide it, hidden where the region is unknown or has no arena fiends, fiends at the maximum drawn
  muted. The [x] was finding 1.
- **API 41:** `ffxu.state.arena.monsters` and `ffxu.state.arena_region` are read-only views (`ReadOnly`), both gated
  on `api = 41` (`Api41LuaSeesTheRegionAndTheArenaMonstersFromApi41Only`); the event fires once per change (a pending
  flag), not per frame; the budgets are the other events' (`EventBudgetMs`); `docs/modding.md` has the section.
- **Tests fail first:** the lane's red runs (`.scratch/unity-EditMode.V9IMNSyL.xml`, `SaveNoteTests` 12 of 12 failed;
  `mfzKIrw5.xml`, `ModdingTests.Api41` 7 of 7 failed) and two mutations of mine, each run through the lane's tests
  and then reverted (`review/rv-red.sh`, clean tree after): `Pinned => kept;` fails 4 of 12 `SaveNoteTests`
  (`review/red.txt`); a formation with no weight counting fails 1 of 7 `ModdingTests.Api41` (`review/red-api41.txt`).

## Result lines

- With the three fixes on the first merge: `FFXU compile ok`; EditMode with the brief's filter plus
  `CaptureFloat|ModHudFloatWord|BattleInfoTests`: `RESULT total=699 passed=696 failed=0 inconclusive=0 skipped=3`
  (`review/green-premerge.txt`). The 3 skipped need the game present.
- On `b352fe97e` (the second merge), the same two commands: `FFXU compile ok`; `RESULT total=705 passed=702 failed=0
  inconclusive=0 skipped=3` (`review/green.txt`). The 6 more are lane B483's `ModdingTests.Api38`. In that run
  `SaveNoteTests` is 12 of 12, `ModdingTests.Api41` 10 of 10 (the lane's 7 and my 3) and `CaptureFloatTests` 34 of 34.
- One earlier run failed on my own new assertion (`NotesAreOneLine` expected 121 letters where the cap is 120). The
  assertion was wrong, not the code; it was corrected before the two runs above (`review/green-failed-1.txt`).

## Not run

- The lane's live x-left checks. No fix changes drawing (the window, its rows and its colours are the same), and
  `--selftest-capture-helper=region` toggles the setting through the host, not through the [x]; the [x] is
  EditMode-tested with a real click on the view's button.
- Other languages, IL2CPP and windowed x-left runs (the lane did not run them either).
- I read no pictures.

## Follow-ups

- **At land:** API 39 (B484) and 42 (B485) are not landed yet. Their events go into `ModEvent` and `EventNames` in
  API order, 39's before `ArenaRegionChanged` and 42's after it, with their `FirstApi..Event` gate between the 38 and
  41 lines: the gates are thresholds on the event's place.
- B485's count window (default off) could use `close_setting` the same way.
- A general `ffxu.set_setting` would need a deferred `on_change` (finding 1). Nothing needs it yet.
- A noted quick save that was never pinned by hand shows "Pinned", and its Pin row stays disabled until the note is
  cleared (the brief's rule, test-pinned). To keep a noted save for good: clear the note, then pin it; the notice
  after clearing says so.
- A hand-written mod `settings.toml` outranks the card's saved value (the rule for every setting): with `window = true`
  written there, the window is back at the next start after an [x].
- Emoji and other characters outside the Basic Multilingual Plane go from a note without a word.
- The lane's own: the Saves list has no filter, so "searchable by the list filter" has nothing to hook into; a stale
  entry (an edit made from a row the page has since re-read); encounter edits in the enemy editor apply at the next
  room entry, and name edits need a language change or a restart; a room whose encounters span two areas takes the
  area of its lowest arena row.
- `--selftest-capture-helper=region` and its paragraph in `docs/dev-tools.md` do not exercise or mention the [x].

## Owner check (for the lead to paste)

- **Note on a save:** Esc › Saves › highlight a save › Note. Type a line and press Enter. It shows under the name in
  the list and in the details, and that save is never cleaned up. Clear the box and press Enter to remove it; it then
  rotates again unless you pin it.
- **Capture Helper region window:** Settings › Mods › Capture helper: turn the mod on, then *Region window* on. In a
  region with arena fiends a small **Captures here** window lists each fiend with `n/10` (dimmed at 10). Drag it
  where you like; it leaves in towns and at the arena and is back in the next region. Its [×] turns *Region window*
  off: the window stays away until you turn the setting on again.
