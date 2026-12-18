ready d21dd8d97

# B546 save-in-cutscene: REPORT

Branch `lane/save-in-cutscene`. Checks ran on 3cd55b8a6; d21dd8d97 adds only ffxu-dev's docs commit d71b327a6.

**Built.** Native (`abi/saves.rs`): a scripted event that owns the screen in a playable room is a cutscene to save
in, code 7; its pack is the live state and loads at the room's entrance (a sphere's return point where a sphere
script wrote one on this map). The game's save screen, name entry and blitzball read 8, 9, 10. C#: one rule
(`SaveRules`) behind F6, F12 Save now, Esc › Saves, the Quit page and mods' `request_quick_save`; a cutscene save
says so in its details, toast and load question ("…The save resumes at the room's entrance."). Undo-a-load is
unchanged. Docs: `docs/dev-tools.md`. Lua: nothing new.

**Fail first.** `0d491e787` SaveRules tests, `7fbf6cf13` the native check (`logs/native-fail-first*.log`), plus rule
unit tests and `SavesMenuTests`.

**Checks.**
- `tools/native.sh clippy`: EXIT 0. `tools/native.sh test linux`: 1041 passed, 0 failed, 2 ignored.
- `tools/unity.sh check`: ok. EditMode, the brief's filter: 179/179. `check-test-filter.py`: ok.
- `tools/unity.sh test EditMode` (whole): 6599 passed, 2 failed, 49 skipped of 6650. Both pass alone (2/2), other
  lanes' allocation tests: `BlitzScorersTests.Api21CardSectionCapAndUnresolvedNameRetryAndZeroAllocVersionPoll`,
  `EffectAllocTests.EffectBlendMatchDoesNotResizeDictionariesForOpeningDrawCount`.
- Live, x-boss hidden: `tools/xleft.sh --host x-boss run --headless --fresh --timeout 900 -- --selftest-cutscene-save
  --devsave=6 --cutscene-save-shots --language=en --assume-focus`: PASS. Dev 6 (map 70, story 111, party 00-FF-FF):
  F6 Q-1, Esc › Saves Q-2, F12 Anywhere save 1, each loaded back to the same room, story and party; the room up
  again at event frame 0 (9 the first time), the scene again at 95 (began at 97), no title frame, black 0.00 s.
  Dev 22 (map 267, story 402, party 01-00-05): scene at 1041, again at 1040. Dev 71 has no cutscene in 60 s (named,
  not saved in).

**Fixed on the way.** The first rule gave the title code 4 before its menu was idle and broke B14's headless title
test (1040/1); `d4ca41d0a` restores 2 before the menu, 4 with it idle.

**Not working, not covered.** Dev 71 has no cutscene natively. Never live (rule tests only): the sphere return
point, movies, blitzball, name entry. No frame-time measure.

**Next lane.** Nothing to merge from `lane/cutscene-saveload`. Owner: save with F6 or F12 in a cutscene, read the
toast and the load question, load it.

**Left in `.scratch/save-in-cutscene/`:** `REPORT.md`, `PROMPT.md`, `logs/`, `stills/` (18).

## Stills

Not viewed by this agent; 1280x720, none black. `stills/cutscene-save-<6|22>-<key|page|now>-<step>.png`.

- `-scene` (key, page, now): the cutscene as the self-test first sees it, no menu or toast (6: Besaid's dark opening,
  mean luma 62; 22: Luca, luma 93-113).
- `key-toast`: that scene with the toast "Quick saved: Q-1  ·  The save resumes at the room's entrance." (22: Q-3).
- `page-page`: Esc › Saves, Quick save enabled, the new row Q-2 (22: Q-4) with its cutscene details.
- `page-prompt`: "Load Q-2?" and "Leaves this cutscene; progress since your last save is lost. The save resumes at
  the room's entrance."
- `-again` (key, page, now): the scene playing again after that way's load, no loading cover.
