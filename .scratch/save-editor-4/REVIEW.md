land with follow-ups
reviewed head 211bd993e

# B457 save-editor-4: review (Opus high)

Branch `lane/save-editor-4`. Implementer said it was ready at 40185cb49. I merged ffxu-dev twice:
- 5d5d84954: B445 was in, B422 was not yet;
- 211bd993e: B422 (API 35) and B444 had landed.

## API numbering

`CurrentApi = 36`. The order is 34 B445, 35 B422 and 36 B457, and all three are on ffxu-dev now.

The second merge kept 36 and took the "landing next" note off 35 in `ModManifest.cs`. `docs/modding.md` keeps the "API version 35" section before "API version 36".

The API gates still hold (tests pass):
- A mod at 35 sees none of API 36 (`SaveEditorTests`).
- AbilitiesUnlearn, CaptureFloat and ModdingTests pin 36.

## Findings

### 1. Key items the game's own code checks could be released in one press (fixed)

The 19-id story list is right for what it covers: every key item a shipped event script asks for by id (`0x0160`, `MsImportantGet`).

I widened the census to the battle scripts (`battle/btl` and `battle/mon`, 800+ and 350+ files). They ask for no key item.

The engine itself does ask, though. The only constant-id `MsImportantGet` calls in FFX.exe are:
- `0xa01e` Summoner's Soul;
- `0xa01f` Aeon's Soul;
- `0xa022` (blank name, hidden in the UI).

`MenuSummon_Open` uses them to show the Aeons menu's Customize row (`0xa01e`/`0xa022`) and Learn row (`0xa01f`). `TkMn2BuildItemList` kind 3 builds the grow list from `0xa022`.

Both Souls are one-time pickups. Releasing one hides Customize or Learn until it is held again, so it can break progress. Both are now on the confirm list. The fix:
- adds `ENGINE_KEY_ITEMS = [0xa01e, 0xa01f, 0xa022]`;
- makes `is_story_critical` check both lists, which covers both the read path's `story` flag and the release check.

Jecht's Sphere (`0xa020`) is checked by no script and no engine routine, so it stays a one-press release. A test pins that.

- Fix: **1ef215bb6**.
- New test `key_items_the_aeons_menu_checks_need_a_second_press` runs the game's own `menu_summon_open` with a recording call hook. It checks that the ids asked for are exactly `[0xa01e, 0xa01f, 0xa022]`, and that each one is refused with `STORY_CONFIRM` without confirm.
- Red before the fix: "0xa01e: the game checks it".
- Same commit: the census test `story_key_items_match_shipped_scripts` now covers event, battle and monster scripts, with per-kind file floors. `docs/modding.md` describes the wider `story` flag.

Live, devsave 108 (`.scratch/save-editor-4/review/stills/06-key-items-fixed.png`): Summoner's Soul and Aeon's Soul show "game checks" and "press twice to release", and Jecht's Sphere stays plain.

### 2. Native write safety (no change needed)

- Every slice 4 edit goes through the game's own routines and nothing else:
  - `MsSaveItemUse` 0x790550 (count, add, remove);
  - `MsImportantSet` / `MsImportantReset` 0x790930 / 0x7907a0;
  - `TkMsImportantSet` 0x88e790 (primer plus its letter through `TOSetCollectBit`).
- Every edit goes through slice 1's queue. `run` re-checks `gate` at the parked frame boundary, and the gate refuses:
  - battle, cutscene, menus and the sphere grid;
  - the save screen;
  - a room change.

  Cheat mods must be on (host side).
- Bounds:
  - item `0x2000..=0x206f`;
  - count `0..=99`, refused with "out of range";
  - key item `0xa000..=0xa07f`;
  - primer `1..=26`.

  `slice_4_edits_parse_and_validate` covers them.
- A full bag refuses a new item with "the inventory is full" and writes nothing (a whole-memory compare). A zero-count slot counts as free, as in the game. A held item changes its own slot only (no duplicate stack). Count 0 removes the item the way using the last one does.
- The diff tests compare all 8 MB of test memory before and after each write, against an exact list of changed bytes. A stray byte anywhere fails them.
- The developer-save test runs the inventory rules on real saves.

### 3. Stills (read all 11, no retake needed)

All 11 are fine at 1280×720:
- names are the game's text and fit their cards;
- the "Held"/"-" badges and the gold "game checks" mark read clearly;
- in 09 and 10 both windows are visible: the Save Editor and the Primer Helper ("(25/26)" changes to "(26/26)").

Nits (follow-ups, not blockers):
- The self-test's toast stack (four "Save Editor: …" toasts) covers the window's lower cards and Close for a few seconds. A player sees the same after quick edits.
- The title's fold mark is a bare "v" (same as B460's fixed-width fold marks).

### 4. Mods-page cap (leave for slice 5)

31 of 32 entries are used. `MaxActions = 32` (`ModHost.Api12.cs:52`) is a documented per-mod API limit ("32 actions a mod"), pinned by ModdingApi12Tests, ModdingApi16Tests and SaveEditorRoomFlagsTests. It is not a one-line internal constant. Raising it changes the mod API contract and needs a new API number, so I left it for slice 5, which will need room anyway.

### 5. Cost

- With the window closed nothing runs per frame. The mod listens only to `map_loaded`, `battle_end` and `menu_open` (pc), and has no per-frame hook.
- The window is built by `ffxu.task`:
  - 16 cards a slice, then `ffxu.yield()`;
  - a generation check drops a stale build;
  - a full bag (112 cards) is 7 slices plus the head, each well inside the handler budget.
- `SaveEditorTests` pins 0 B between events.

## Fixes

| Commit | What |
| --- | --- |
| 5d5d84954 | first ffxu-dev merge (unions; API 36 above B445's 34) |
| 607ce9ed2 | test backend stubs for B445's `room_flags`/`reload_room` (fixes the post-merge E0046) |
| 1ef215bb6 | Summoner's Soul and Aeon's Soul (and `0xa022`) need confirm; census covers battle and monster scripts |
| 211bd993e | second ffxu-dev merge (B422 API 35 and B444 in; CurrentApi 36) |

## Checks (on 211bd993e)

- `tools/native.sh clippy`: clean.
- `tools/native.sh test linux` (full, since the merge brought in native changes): 1008 passed, 0 failed, 4 ignored. Earlier, the save_editor filter on 1ef215bb6 gave 33 passed, including the new test and the widened census.
- `tools/native.sh install-unity linux`: ok, built at 211bd993e.
- `tools/unity.sh check`: ok.
- `tools/unity.sh test EditMode "SaveEditor|Modding|ModActions|AbilitiesUnlearn|CaptureFloat|PrimerHelper|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|GrantParty|SpherePlayback"`: 377/377. Before the second merge, the brief's filter alone gave 353/353.
- Live on x-left, headless (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/save-editor-4-review`):
  - Command: `--selftest-save-editor-lists --devsave=108 --mods --language=en --assume-focus --mute`.
  - Result: **PASS**, 0 exceptions in log-scan, with the player rebuilt with native at 211bd993e.
  - The run covered items +1/−1, an add and a remove, key items with the second press, a primer with the Primer Helper following, and save+reload.
  - My first live run used a plug-in still built at 607ce9ed2: `test` builds no cdylib for install. The rerun installed the fresh one, and its still shows the new marks.

## Follow-ups

1. Toast stack over the Save Editor window: move the toasts clear of a centred mod window, or show edits in the window's own line.
2. The fold mark "v" is part of B460.
3. Mods-page cap 32: raise it with a new API number in slice 5.
4. The self-test picks the first named story key item (0xa002, Cloudy Mirror). It could also release and re-hold Aeon's Soul to exercise the engine-checked path live (today it is covered natively and by the still).

## Owner check

Esc › Mods › Save Editor (cheat mods on) › Key Items:
- Summoner's Soul and Aeon's Soul show the gold "game checks" mark. Click one: the first click is refused with "press again to confirm", and the second releases it.
- Hold it again and the Aeons menu's Customize/Learn rows come back.
- Jecht's Sphere releases in one click.

On the Items tab, set a count, add and remove an item. On the Primers tab, toggle a primer and watch the Primer Helper follow.

## Pictures

- Lane stills (1280×720): `/data/projects/ffx-unity-wt/save-editor-4/.scratch/save-editor-4/stills/01-mods-cheats-off.png` … `11-after-reload.png`.
- Review stills:
  - `.scratch/save-editor-4/review/stills/06-key-items.png`: stale plug-in, no marks on the Souls.
  - `.scratch/save-editor-4/review/stills/06-key-items-fixed.png`: after the fix, marks on Summoner's Soul and Aeon's Soul.
