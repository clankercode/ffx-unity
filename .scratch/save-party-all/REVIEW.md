land with follow-ups
reviewed head cb99ad74d

# B420 save-party-all: review

Lane commits `5e4084800..cd5ac62be` (REPORT `cd5ac62be`), `ffxu-dev` merged at `5e015b484` (clean auto-merge of `docs/dev-tools.md`, both sides kept; native plugin rebuilt and installed at `5e015b484` with `ffxu_mesh_matrices` verified). Five review fix commits (`48639822b..cb99ad74d`) fix all defects found.

## Findings

1. **Critical, fixed (`48639822b`): `SaveLibrary.ReadParty` leaked aeons and unjoined/corrupt entries, and `AnywhereSaveTests` was never run after the fix.**
   - `SaveLibrary.ReadParty` checked `id >= 18` on `g_SaveInParty` / `g_SaveOutParty`, letting aeon IDs `8..17` into the party table whenever an aeon ID appeared in a slot.
   - It did not check `ply_save[id] + 0x2c` flags on front/reserve slots, so an all-zero `0x6900` save (where slot bytes are `0`) listed phantom Tidus (`0/0 HP`), and unjoined characters in slots were not rejected.
   - Because the lane ran the EditMode filter `SaveLibrary|AnywhereLoad|Saves|...` (missing `AnywhereSaveTests`), three tests in `AnywhereSaveTests` were actually failing on `cd5ac62be` (`ReadPartySkipsRepeatedAndUnknownSlotsAndKeepsAShortFrontLine` listed Valefor `8`, `SelectedSaveReadsPartyStatsFromItsOwnGameRecord` listed phantom Tidus `0` from the uninitialized reserve, and `ReadPartyListsJoinedMembersWhoAreAwayAfterTheReserveAndNoAeons` had a mismatched Seymour fixture).
   - Offsets and bits were verified against `upstream/ffx-rust` (`docs/formats/save.md`, `ffx-battle/src/save.rs`, `ffx-battle/src/minor.rs`, `ffx-system/src/tolib.rs` `player_list_init`, `ffx-state/src/read.rs`) and cross-checked against all 110 developer saves in `.scratch/save-party-all/scan.txt`: 110/110 exact match (`0` diffs).
   - Fixed by restricting front/reserve slots to `0..7` with valid join flags (`(flags & 0x11) != 0` and unused high bits `0xe0` clear), extracting a bounds-safe `ReadOnlySpan<byte>` `ReadParty` overload (zero `MemoryStream`/`BinaryReader` allocation, handles `0x64f8` PS2/dev saves, returns empty without throwing on short `< 0x642c` or corrupt `0x00`/`0xff` buffers), while preserving `ReadParty(SaveEntry)`'s `InvalidDataException` on damaged slot files (`SaveGuardTests`).
2. **High, fixed (`f00cfe515`): `SavePartyTest.Install` hijacked `SaveTest`'s `--selftest-save-party=NAME` flag.**
   - `SaveTest.cs` already reads `GameSettings.Arg("selftest-save-party")` under `--selftest-saves`. `SavePartyTest.Install` checked `GameSettings.Flag("selftest-save-party") || GameSettings.Arg("selftest-save-party") != null`, which would install `SavePartyTest` alongside `SaveTest` and fight over input capture.
   - Restricted `SavePartyTest.Install` to bare `--selftest-save-party` when `--selftest-saves` is absent.
3. **Medium, fixed (`48639822b`): `SaveHeader.Party` was unread.**
   - Confirmed zero readers across the repo. Removed `SaveHeader.Party` (eliminating a `new byte[7]` allocation per listed save header and removing a misleading API over menu-memory bytes).
4. **Medium, fixed (`d2d01be96`, `7deaf8010`): compact details layout edge cases.**
   - Compact mode checked `_body.layout.height` instead of `_detailsScroll.layout.height`, missing stacked `.save-body-narrow` panes where details only get part of `_body`.
   - Compact picture width (`84 * aspect`) had no cap against pane width, and `.save-picture-frame`'s `min-height: 84px` overrode `max-height` when width-capped for wide 21:9 thumbnails, letterboxing the frame and squeezing `Play time` / `Gil`. Fixed by capping compact width to 36% of pane width, clearing `min-height: 0` in `.save-details-compact .save-picture-frame`, setting `style.height = compactH`, and enabling `flex-wrap: wrap` on `.save-details-compact .save-meta-row`.
   - Also reset `PartyFrontLineForTest = 0` on selection change in `ShowDetails` and fixed `SavePartyTest`'s default scale tag when `--party-ui-scale` is omitted.
5. **Medium, fixed (`cb99ad74d`): test fixture bugs and missing coverage.**
   - `AnywhereSaveTests.PartySave` called `Array.Copy(header, bytes, header.Length)` (writing to offset `0` instead of `5`), leaving header bytes `+5..+0xb` as `0xff`, which had made early-save tests fail artificially before the fix.
   - Fixed `SelectedSaveReadsPartyStatsFromItsOwnGameRecord` and `SplitPromptInstantLoadPlacementMathAndSavedPartyMpWork` to initialize body party slots/flags instead of relying on zeroed slots.
   - Added edge-case tests (`ReadPartyRejectsCorruptShortUnjoinedAndAeonEntriesAndReadsOldSaveSize`), multi-aspect/scale/screen fit tests (`SevenPartyRowsFitAcrossAspectsScalesAndScreens`: 4:3, 16:9, 21:9; 85%-150%; Esc menu, standalone Save and Load; 21:9 thumbnails + 102h / 9,999,999 Gil), and a zero-allocation / read-once test (`DetailsPanelDoesNotAllocatePerFrameAndReadsPartyOncePerSelection` using `Allocations.LeastBytes`).
6. **Per-frame allocation and read-once check: verified sound.**
   - `AnywhereLoadView.SetPlace` early-returns on unchanged strings/flags (`0` managed bytes across 60 steady-state ticks in `Allocations.LeastBytes`).
   - `ShowDetails` early-returns on `ReferenceEquals(entry, _shown)`; `PartyReadCountForTest` stays `1` across repeated `ShowDetails`/`UpdateActions` calls on the same save and increments to `2` only when selecting another save.

## Fixes

- `48639822b` `lane(save-party-all): review: fix ReadParty guards and remove SaveHeader.Party`
- `d2d01be96` `lane(save-party-all): review: compact width cap, narrow-pane height and tag`
- `f00cfe515` `lane(save-party-all): review: stop SavePartyTest hijacking SaveTest`
- `7deaf8010` `lane(save-party-all): review: clear compact picture min-height for 21:9`
- `cb99ad74d` `lane(save-party-all): review: fix party tests and add edge/layout/alloc coverage`

## Checks

- **Baseline after merge (`5e015b484`):**
  - `tools/native.sh build linux && tools/native.sh install-unity linux`: ok (`libffx_unity_core.so` exports `ffxu_mesh_matrices`).
  - `tools/unity.sh test EditMode "Save|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: 221 run, 215 passed, **3 failed** (all in `AnywhereSaveTests`), 3 skipped (game-gated).
- **After fixes (`cb99ad74d`):**
  - `tools/unity.sh check`: `FFXU compile ok`, exit 0.
  - `tools/unity.sh test EditMode "Save|AnywhereLoadPopupTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: **254 run, 251 passed, 0 failed, 3 skipped** (the 3 game-gated tests: `NativePotionEditSavesShowsAndRevertsWhenTheGameIsPresent`, `PrimerScanTimeOnTheDeveloperSaves`, `NativeSceneLineSavesSearchesAndRevertsWhenTheGameIsPresent`). Includes `AnywhereSaveTests` (15/15), `AnywhereLoadPopupTests` (34/34), `SaveGuardTests` (21/21), `SaveOrderTests` (15/15), `SavesMenuTests` (48/48), and all 5 guard suites.
  - `python3 -I tools/check-privacy.py`: clean.
  - `tools/unity.sh build linux64`: `Succeeded (0 errors)` at `cb99ad74d`.
- **Live (`x-boss`, hidden, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/save-party-review`, developer saves only, all 4 screens via `--save-party-screens`, 0 exception/error lines each):**
  - 16:9 `1920x1080`, 150%, Remastered, `--devsave=110 --save-party-expect=7`: PASS (compact, pane 288/367 px, 7 rows, 5 px rule, table 164 px in view on Anywhere tab, Classic tab, Save screen, Load screen).
  - 16:9 `1920x1080`, 85%, Classic look (`--look=classic`), `--devsave=110 --save-party-expect=7`: PASS (roomy, pane 430 px, 7 rows, 7 px rule, picture 253x142..288x160, table 180-181 px in view on all 4 screens).
  - 4:3 `1440x1080`, 150%, Remastered, `--devsave=110 --save-party-expect=7`: PASS (roomy, pane 430 px, 7 rows, 7 px rule, picture 251x141..287x159, table 181 px in view on all 4 screens).
  - 21:9 `2560x1080`, 150%, Remastered, `--devsave=110 --save-party-expect=7`: PASS (compact, pane 288/367 px, 7 rows, 5 px rule, picture 149x84/152x84, table 164 px in view on all 4 screens).
  - 16:9 `1920x1080`, 150%, Classic look (`--look=classic`), `--devsave=10 --save-party-expect=4`: PASS (compact, 4 rows Tidus/Wakka/Lulu | Yuna, unjoined members and Valefor excluded, all 4 screens).

## Stills inspected

- Lane stills (`.scratch/save-party-all/stills/`): `save-party-devsave110-{85,150}-{save-screen,load-screen,anywhere,classic}.png`, `save-party-devsave10-{85,150}-{anywhere,classic}.png`, `save-party-devsave31-{85,150}-{classic,save-screen}.png`.
- Review stills (`.scratch/save-party-all/review-stills/`):
  - `r1-16x9-150-rem/save-party-devsave110-150-save-screen.png`
  - `r2-16x9-85-classic/save-party-devsave110-85-anywhere.png`
  - `r3-4x3-150-rem/save-party-devsave110-150-{anywhere,save-screen}.png`
  - `r4-21x9-150-rem/save-party-devsave110-150-{anywhere,save-screen}.png`
  - `r5-16x9-150-classic-dev10/save-party-devsave10-150-anywhere.png`

## Follow-ups

1. Owner check on save 638 (Classic book, Save game screen and Esc -> Saves, 85% and 150%) to confirm all seven party members appear with the rule under the front line.
2. Minor cosmetic nit (low priority): in roomy mode (`>= 385 px`) with 1-4 party members, `.save-detail-intro`'s `flex-grow: 1` leaves spare vertical space between the Play time / Gil bar and the party table once the picture caps at 200 px, anchoring the short table to the bottom of the pane. Visually tidy, no overlap.
3. Optional: stock `MenuSave_PackSave` still writes front-line-only headers when `MENU_PLAYERS` is short; FFXU no longer reads those header bytes, so only external header-only tools would see it.

## Clean-up

- Restored Unity-resaved `Assets/FFXU/Settings/*.asset` and `ProjectSettings/*.asset`.
- Removed box run folder `/data/shared/ffxu-runs/save-party-review` (`tools/xleft.sh --host x-boss clean --all`, 401M freed).
