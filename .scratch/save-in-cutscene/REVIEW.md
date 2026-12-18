land with follow-ups
reviewed head e50bbc161

# B546 save-in-cutscene: REVIEW

Reviewer: muse-ember (independent review-and-fix). Brief: `docs/lanes/briefs/B546-save-in-cutscene.md`.
Lane head reviewed: `e50bbc161` (after merging `ffxu-dev` 7397cccfe in `fb13c7770`; no overlap with lane files).

## Findings

**F1 (lead finding, layout). Confirm dialog too narrow.** The load-question dialog in
`stills/cutscene-save-22-page-prompt.png` wrapped its note onto 7 lines of 1-2 words: the note's max width was
capped by the short heading ("Load Q-2?") and the button row, so every caller with a short heading paid the
squeeze. The brief also requires every entry point to say the same thing in a usable dialog at any window size.

**F2. Mods' quick save missed the movie test.** `ModRuntime.RequestQuickSave` called `SaveRules.SaveReason`
without the movie flag, so a mod asking for a quick save during an FMV got the in-engine cutscene answer (code 7
text) instead of the title-screen treatment F6 gives. The brief names mods' `request_quick_save` as one of the
entry points that must agree.

**F3. Undefined save codes borrowed the game-over text.** `SaveRules.LoadRoute` mapped every code `>= 8` to the
game-over refusal. Codes 8-11 are real (save screen, name entry, blitzball, game over), but an unknown code
(12+, negative) was handed the game-over wording by accident rather than the generic "Not right now".

**F4. SceneHold only accepted code 2.** `SceneHold.Rule` required save availability 2; a hidden-walker scene
answering the new cutscene code 7 was never held, so FFXU treated it as the field (directions/minimap leak
through) exactly where the sphere-playback scenes live. The once-per-room diagnostic logged the same miss.

**F5 (test gap). Native prompt cases untested.** The native rule's menu/open cases (save screen, sphere grid,
airship, name entry, blitzball) and "battle never answers 7" had no unit tests pinning them.

**F6 (doc looseness, no code).** F12 Save now packs through the native path directly; there is no C#-side
`SaveReason` check on that path, so `docs/dev-tools.md`'s "same rule" claim is loose. The behaviour is still
consistent (the native rule refuses the same states), so this is a follow-up, not a fix.

## Fixes (each committed separately, privacy-checked, no attribution)

- `1dbceeead` — confirm dialog sizes to its note: note width now follows the note's own widest run capped at
  380px and by the scrim (minus margins/keyboard), never below the button row; a previous rename's pinned card
  width is cleared on Ask. Tests: `PopupNoteMaxWidthSizesToItsTextCappedByWindowAndKeyboardCentersOnList`
  (pure rule) and the rewritten `PopupNoteWiderThanShortHeadingStaysInsideCardAndKeyboardCentersOnList`
  (note > heading width, note height < 60px, card fits window, centring kept).
- `392926286` — mods' quick save passes the same movie test as F6
  (`SaveRules.SaveReason(game.SaveAvailability, Media.MovieView.Instance is { PictureVisible: true })`).
- `3b1fdbddd` — codes 8/9/10/11 keep their refusals; unknown codes (>= 12, negative) answer "Not right now".
  Tests: `SaveReason(12)`/`(-1)`/`CanSave(12)` plus a zero-allocation test (`SaveReasonAndCanSaveAllocateNothingPerCall`).
- `ce8e303c3` — `SceneHold` accepts code 7 alongside code 2 (new `SaveScene` const, Rule + once-per-room log).
  Test: `ACutsceneSaveCodeIsHeldLikeABlockedOne`.
- `e50bbc161` — native rule tests: `a_scene_is_no_game_menu_screen_whatever_its_slot_or_room` (menus
  0x80000/0x1/0xffffffff, map 382, control 0x83) and `a_battle_never_answers_a_scene_save_code`.

Red-first evidence (`logs/review-red3.log`, fixes reverted): 4 named tests fail on the old code —
`PopupNoteWiderThanShortHeadingStaysInsideCardAndKeyboardCentersOnList`, the `SavingIsAllowed…` SaveRules
extension, `SaveReasonAndCanSaveAllocateNothingPerCall`, and `ACutsceneSaveCodeIsHeldLikeABlockedOne`.
Honest caveat: the allocation test's red run may be incidental via the unknown-code refusal path rather than
proof of allocation; it is green (0 B) on the fixed code.

## Checks (on e50bbc161)

- EditMode, filter `SaveRules|SavesMenu|SaveAnywhere|LoadAnywhere|QuickSave|AllocationWindowsRuleTests|UiOrderTests|AnywhereLoadPopup|SpherePlaybackControl|QuitCodes|SelfTestRetapGuard|FloatSortGuard`
  (`filter.txt`): **168 passed / 0 failed / 0 skipped** (result XML total=168). `check-test-filter.py`: ok.
- Native `tools/native.sh test`: **1145 passed / 0 failed / 4 ignored** across 28 suites (core 1044/0/2,
  including both new `saves.rs` tests ok). `tools/native.sh clippy`: clean (`Finished dev profile`, no errors).
- Player build `tools/unity.sh build linux64`: Succeeded (0 errors).
- Live on **x-left** (headless, fresh): `--selftest-cutscene-save --devsave=6 --cutscene-save-shots
  --language=en --assume-focus` — **PASS**. Dev 6 (map 70, story 111, party 00-FF-FF): F6 Q-1, Esc › Saves
  Q-2, F12 Anywhere save 1 — each loaded back to the same room/story/party, room up again at event frame 0
  (9 the first time), scene again at 97-99, no title frame, black 0.00 s. Dev 22 (map 267, story 402,
  party 01-00-05): Q-3/Q-4/Anywhere save 2 the same way, scene at 1041-1042. Dev 71: no cutscene in 60 s
  (named, not saved in). Log-scan: 0 exceptions.
- `git diff --name-only ffxu-dev...HEAD`: 18 files, no picture/frame/clip/dump.

## Implementer quality (glm-5.4)

Strong. The exactly-once mechanism (pack a live snapshot at the boundary, load lands at the room entrance so
the room event replays from frame 0, flags set during playback are set once on replay) is correct and well
reasoned, and the native rule covers the prompt's whole case list (room change, battle/game-over via field 3,
FMV, blitzball, name entry, sphere grid/airship, sphere return point). Fail-first commits and the live
self-test with per-way stills are exactly the lane discipline asked for. Weaknesses found in review: the
confirm dialog reused the heading width as its ceiling (F1), the mod entry point skipped the movie test every
other entry shares (F2), and two rule edges (unknown codes, SceneHold's code-2-only test) were left implicit.
All fixed above; none undermine the mechanism.

## Follow-ups

- F12 Save now has no C#-side `SaveReason` check (delegates to the native pack); tighten `docs/dev-tools.md`
  wording or route it through the same answer so the "one rule" claim is literal.
- Never live: sphere return point, movies, blitzball, name entry (native/EditMode rule tests only).
- Dev 71 has no cutscene natively; a third live room would still be worth having.

## Owner check

In a build: during any in-engine cutscene (e.g. a character entering a room), press F6 (or F12 right now, or
Esc › Saves › Quick save). The toast reads "…· The save resumes at the room's entrance." Then load that save
(it asks "Load …? Leaves this cutscene; progress since your last save is lost. The save resumes at the room's
entrance."): the room comes back at its entrance and the scene plays again from the start.

## New stills (retaken after the fix, x-left live run 20261218-171922-132820)

- `.scratch/save-in-cutscene/review-stills/cutscene-save-6-page-prompt.png` — the Saves page with the load
  question over it: "Load Q-2?" with the note wrapping cleanly over two lines ("Leaves this cutscene; progress
  since your last save is lost. The save / resumes at the room's entrance.") and Cancel/Load buttons below,
  instead of the old 7-line squeeze. The save's details on the right read "Made in a cutscene: it loads at the
  room's entrance, where the scene starts over."
- `.scratch/save-in-cutscene/review-stills/cutscene-save-6-key-toast.png` — Tidus mid-cutscene in the water
  with the toast top-right: "Quick saved: Q-1 · The save resumes at the room's entrance."
- `.scratch/save-in-cutscene/review-stills/cutscene-save-6-page-page.png` — the Saves page after the page
  quick save: Q-2 selected, its details saying it was made in a cutscene and loads at the entrance, with the
  toast repeated in the header.
- `.scratch/save-in-cutscene/review-stills/cutscene-save-6-key-again.png` — the scene playing again after the
  F6 save was loaded back (Tidus in the water, scene restarted).
