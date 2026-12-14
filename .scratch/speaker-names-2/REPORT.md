ready 0403ea268
# B337 speaker-names-2: report

## Owner reports addressed
- `2026-12-14 10:20 mtgz02` (build 168/177, Remastered): dialogue subtitles lacked proper name formatting and detection
  from first principles. `mtgz0200` opens cutscene dialogue on **Window 1** (`X=256, Y=448, Anchor=4, Style=1,
  Flags=0x2002`); B274's `MessageView.cs` gated speaker splitting on `m.Window == 0` and classified `window > 0` as
  borderless route-map labels.
- `2026-12-14 18:52 bvyt13` (build 177, Remastered, Bevelle Chamber of the Fayth): the fayth's speaker line in `bvyt13`
  (`Window=0, Anchor=4, Style=1, Flags=0x2002`) is plain text not present in `g_MacroDic` sections 6/7 or
  `g_SaveChrNames`, so B274's text-only lookup left it unsplit.

## What tells a speaker line apart in FFX (first-principles evidence)
We disassembled `FFX.exe`'s TO message subsystem, audited all **397 event scripts** (36,814 `Native_MsgOpen` calls) and
all **863 battle formation scripts** (1,158 battle message calls), and checked every exported message table across all
**8 shipped languages** (`.scratch/speaker-names-2/audit_scripts.py`, `audit_battle_and_wins.py`, `census_v2.py`).

1. **The game's own signal: `g_MsgWindows[window] + 8` (`TOSetMessageType`, `0x008b8bb0`).**
   - Scripts set window flags via `Native_MsgSetFlags(window, flags)` (`0x009d`), which calls `TOSetMessageType(i, type)`.
     `TOSetMessageType` stores `g_MsgWindows[i] + 8 = type & 0xf` (message kind `0..=3`) and runs `TOInitMessageCallBack`
     (`0x008df6d0`), indexing the 4-row `0x24`-byte callback table at `0x00c5b1b0`:
     - **`kind 0` and `kind 1`** (identical rows): draw `0x008dea40` (`TODrawMessageText_008dea40`), size `0x008de210`,
       layout `0x008de370` — plain text; line 0 is body text, never a speaker.
     - **`kind 2` and `kind 3`** (identical rows): draw `0x008dee00` (`TODrawMessageWaitNamesp`, switched to `0x008dfea0`
       `TODrawMovieMessageWaitNamesp` in movie mode `g_MessageWindowMode == 1`), size `0x008de250`, layout `0x008de5d0`
       — **speaker-name mode**. Line 0 (before the first `0x03` line break, per page on multi-page messages) is the
       speaker line: FFX gates it on `g_MsgWindows[i] + 0x22` (`MsGetSaveConfigCreditName` `0x0113079c` bit 5
       `|| 0x00c59558 == 1`) and leaves line 0 untranslated even in `0x4000` Al Bhed windows (`0x6002`/`0x7002`). When
       no one speaks (narration, route-map labels, speakerless movie subtitles — 6,454 EN event messages), scripts start
       line 0 empty (`\n...` or non-drawing control codes only).
2. **Full-game script audit:**
   - **397 event scripts (36,814 `MsgOpen` calls):** 28,020 calls use `kind = 2` (`0x3002`: 19,235; `0x2002`: 8,375;
     `0x7002`: 266; `0x6002`: 144) and 8,794 use `kind = 0` or `1` (`0x0000`: 8,607; `0x0001`: 93; `0x2000`: 76;
     `0x4000`: 17; `0x2001`: 1). Zero messages are opened under both Namesp and non-Namesp kinds (`both_kinds = 0`).
   - **863 battle formation scripts (1,158 battle message calls):** `kind = 2` (`Style = 1`) covers all 887 dialogue calls
     (`TODrawAMES_EVJIMAKU` `0x7072`: 866; `TODrawAMES_EVJIMAKU_ALBHED` `0x70b7`: 12; `TODrawAMES_CENTERMES` `0x7120`:
     9), with 0 suspicious first lines across 500 EN / 535 JP Namesp battle lines; `kind = 0` (`Style = 0`, `TODrawAMES`
     `0x7042`: 271) covers every battle tutorial box.
3. **Why `mtgz02` and 33 other rooms stayed unsplit in C#:**
   - `MessageView.cs` required `m.Window == 0 && !blitz`, and `IsBorderlessLabel` treated `(window > 0 || frame.Anchor != 4)`
     as a route-map label. Across the full event script corpus, **417 cutscene dialogue lines across 34 rooms** open on
     **Windows 1 and 2** (e.g. `mtgz0200`: 54, `klyt0100`: 37, `bika0100`: 26, `hiku0500`: 21), all with `Anchor == 4`,
     `Style == 1`, `kind == 2`. Every borderless route-map label uses `Anchor != 4` (0 route-map labels use `Anchor == 4`).

## The rule
- **Native (`native/ffx-unity-core/src/message_text.rs`):**
  - `msg_window_kind(mem, window)` reads `g_MsgWindows[window]` (`TO_MSG_WINDOWS + window * 4`) through the tracked
    `Overlay` (so window kind changes invalidate `TextCache` automatically); when active (`+0 != 0`), returns
    `Some(mem.read::<u32>(to + 8))`.
  - `speaker_line_for_window(mem, window, raw)`:
    - `Some(2 | 3)` -> `namesp_speaker_line(raw)`: marks line 0 before the first `0x03` break when it draws at least one
      non-space glyph or macro (ignoring `draws_nothing` codes and spaces `0x3a`/`0xfe`, rejecting pen moves `0x07` and
      choice markers `0x10`), and `draws_after` finds at least one non-space glyph or macro after the break.
    - `Some(_)` (`0 | 1`) -> `false` (plain/tutorial/choice windows are never split).
    - `None` (no active TO record, e.g. synthetic test lines) -> falls back to B274's `speaker_line(mem, raw)`.
  - `albhed_text(mem, raw, skip_first_line)` skips Al Bhed substitution on line 0 when `speaker` is true, matching
    `TODrawMessageWaitNamesp`.
  - Marks line 0 with `{08:53}` (`SPEAKER_MARK`) before `0x03`. Battle help/status slots `16..=17` are never marked.
- **Unity UI (`unity/FFXUnity/Assets/FFXU/Runtime/UI/MessageView.cs`):**
  - `IsBorderlessLabel` checks `frame.Anchor != 4` instead of `(window > 0 || frame.Anchor != 4)` so centred
    (`Anchor == 4`) Windows 1–2 cutscene subtitles keep subtitle placement and `SubtitleScale`.
  - `IsSpeakerEligible(bare, frame, blitz, choice, optionFlags, pitched)` drops `m.Window == 0` and narrows `!blitz` to
    `!(blitz && IsCornerAnchor(frame.Anchor))`, keeping choices, pitched logs, and corner blitzball tags excluded.
- **Docs (`docs/dev-tools.md`):** updated the B274 paragraph to document B337.
- **Commit:** `0403ea268`.

## Census (8 languages; `.scratch/speaker-names-2/census_v2.py` -> `census.txt`, `census.json`)
Per-page counts across all exported event + battle message tables. **Before** mirrors B274 core detection (`{13}`/`{19}`/
`{1a}` macros + `g_MacroDic` sections 6/7 + `ply_save.bin` default party/aeon names); **After** applies B337's
`g_MsgWindows+8` `kind 2|3` rule (`kind 0|1` -> never split; statically dynamic indices fall back to B274).

| lang | messages | pages | before (B274+party) | after (B337) | gained (distinct) | dropped false splits |
|---|---:|---:|---:|---:|---:|---:|
| `en` | 20,244 | 21,685 | 7,364 | 7,585 | +221 (26) | 0 |
| `jp` | 20,400 | 21,835 | 7,667 | 7,877 | +210 (28) | 0 |
| `fr` | 20,702 | 22,282 | 8,010 | 8,183 | +173 (11) | 0 |
| `sp` | 20,613 | 22,115 | 7,893 | 7,992 | +99 (11) | 0 |
| `de` | 20,904 | 22,412 | 8,211 | 8,422 | +211 (31) | 0 |
| `it` | 21,753 | 23,254 | 7,865 | 8,057 | +192 (15) | 0 |
| `kr` | 20,896 | 22,392 | 8,180 | 8,416 | +238 (33) | 2 (1) |
| `ch` | 22,241 | 23,739 | 8,107 | 8,401 | +329 (38) | 35 (1) |

- **New speaker categories gained** (full per-name breakdown in untracked `.scratch/speaker-names-2/census.json`):
  - The fayth (74 EN lines across `bvyt1300`, `znkd0300`, `znkd0500`, `znkd0700`, `sins0600`).
  - Blitzball stadium announcer & commentator titles across JP/DE/IT/KR/CH/FR/EN (e.g. 80 + 8 lines in JP, 66 in FR,
    70 + 10 + 8 in DE, 78 + 8 in IT, 75 + 8 in KR, 81 in CH, 10 in EN).
  - `{12:30}` dynamic blitzball free-agent farewell speaker macro (60 lines per language).
  - Leading-space battle speakers on the Evrae deck (`hiku15_00`: 17 + 12 lines in EN/KR/CH).
  - Plain-text minor NPCs & group speakers (shoopuf driver, Eternal Calm NPCs, Aurochs team chorus, Guado guards, clerk,
    extras, localized blitzball player names in CH).
- **False splits dropped by B337:**
  - CH: 35 false splits on `kind=0` blitzball scouting choice boxes (`bsvr0400:10`).
  - KR: 2 false splits on `kind=0` choice headers matching the placeholder pre-join party name (`lchb0300:0`).
- **UI display unlock:** removing `m.Window == 0` in `MessageView.cs` additionally unlocks **417 cutscene dialogue lines
  across 34 rooms** on Windows 1 and 2 (`mtgz0200` 54, `klyt0100` 37, `bika0100` 26, `hiku0500` 21, etc.).
- **Hand check of every new split across all 8 languages (~179,714 pages):** 0 false splits introduced by the rule. Only
  two shipped original-game data quirks exist in Namesp tables (where original FFX itself treats line 0 as a speaker):
  `bika0300:45` in FR/SP/IT omits its leading `\n` inside `0x3002`, and `bvmm0600:18` in JP/DE/KR is unreachable cut
  debug text.

## Tests (fail before, pass after)
- `tools/native.sh clippy`: EXIT 0 (`clippy.log`).
- `tools/native.sh test linux`: EXIT 0 — **750 passed, 0 failed, 4 ignored, 0 game-gated skipped** (`native-test.log`),
  including all existing B274 tests and 5 new synthetic-byte tests in `native/ffx-unity-core/src/message_text/tests.rs`:
  1. `namesp_kind_2_and_3_mark_any_non_empty_first_line_as_speaker`
  2. `plain_kind_0_and_1_never_mark_even_dictionary_or_macro_first_lines`
  3. `namesp_refuses_empty_first_line_single_line_spaces_choices_and_pen_moves`
  4. `changing_window_msg_kind_invalidates_text_cache` (also verifies 0 warm-hit allocations and no `MACRO_DIC` reads)
  5. `namesp_albhed_window_leaves_speaker_line_untranslated`
  - **Fail-before mutations:** reverting `speaker_line_for_window` to B274's `speaker_line` and `albhed_text`
    `skip_first_line` to `false` failed tests 1, 2, 4, and 5 (`mut-native.log`, exit 101); mutating
    `namesp_speaker_line` to a naive `raw.contains(&0x03)` failed test 3 (`mut-native2.log`, exit 101).
- `tools/unity.sh check`: EXIT 0 (`FFXU compile ok`, `check.log`).
- `tools/unity.sh test EditMode "MessageView|MessagePages|GameUi|Shadow|Subtitle|MapLayers"`: EXIT 0 (`editmode.log`;
  `GameUiTests` 42/42, `MapLayersTests` 13/13, `MessagePagesTests` 4/4, `MessageTextTests` 1/1, `MessageViewBareTests`
  24/24, `SubtitleScaleTests` 25/25, `ShadowTests` 21/21, `ShadowRuleTests` 20/20), including 2 new synthetic tests in
  `GameUiTests.cs`:
  1. `CutsceneSubtitlesOnNonZeroWindowsAreSpeakerEligibleAndNotBorderlessLabels`
  2. `BlitzballCentredSubtitlesAreSpeakerEligibleWhileCornerTagsAndPitchedLogsAreNot`
  - **Fail-before mutation:** reverting `IsBorderlessLabel` to `(window > 0 || frame.Anchor != 4)` and
    `IsSpeakerEligible` to `!blitz` failed both new tests (`mut-editmode.log`, exit 8; NUnit XML confirmed both `Failed`).

## Live pictures (x-left headless, developer saves only; `.scratch/speaker-names-2/pics/crops/`)
All cropped contact sheets were visually inspected:
- **`fayth-en-4styles.png`** & **`znkd05-en-{Tinted,Badge,Gold,Legacy}-sheet.png`** (Fayth chamber `znkd05`, reached
  from `devsave=93` warped to `znkd07` `134,0` walking into the boathouse to talk to the fayth `165:4`):
  - The fayth's plain-text speaker line (former miss) sits on its own styled line above the dialogue in **Tinted**
    (sky-blue label), **Badge** (rounded dark pill), and **Gold** (gold underlined label), and stays inline in **Legacy**.
- **`party-en-4styles.png`** & **`fayth-en-{Tinted,Badge,Gold,Legacy}-sheet.png`** (`znkd05` + Bevelle Fayth chamber
  `bvyt13` from `devsave=7 --blitz-warp=227,0`):
  - Party lines and non-party story speakers render identically across all four styles (`Tinted`, `Badge`, `Gold`,
    `Legacy`).
- **`former-misses-jp-Tinted.png`**, **`znkd05-jp-Tinted-sheet.png`**, **`luca22-jp-Tinted-sheet.png`**,
  **`fayth-jp-Tinted-sheet.png`** (Japanese, `devsave=93` -> `znkd05` + `devsave=22` Luca cutscene + `devsave=7` ->
  `bvyt13`):
  - The Japanese fayth (`znkd05`) and both Luca former misses (stadium announcer and commentator, B274's explicit known
    misses) split cleanly onto their own Tinted speaker line above the Japanese body text.

## Sweep
`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/speaker-names-2 tools/xleft.sh --host x-left sweep 7 15 27` on the `0403ea268`
player (`sweep.log`):
- `7: PASS, checkpoint matched=True, mean=9.22, 24.1 s`
- `15: PASS, checkpoint matched=True, mean=6.897, 26.7 s`
- `27: PASS, checkpoint matched=True, mean=6.681, 24.3 s`
- **3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference:
  6.897 / 9.220** (`SWEEP_EXIT=0`).
- Both boxes cleaned afterwards (`--host x-left clean --all`, `--host x-boss clean --all`).

## What still misses and why
1. **Multi-line centred subtitles inside `bltz*` events** (`bltz0201` 60 `{12:30}` free-agent farewells; `bltz0000`/
   `bltz0005`/`bltz0006` 11 JP/KR/CH stadium announcer/commentator lines): the native core marks them with `{08:53}`,
   but `MessageView.cs`'s `UsesGamePitch(blitz, layout.Body, shownRowCount)` currently returns `true` for any 2+-line
   window in a `bltz*` event (`pitched == true`), which keeps the blitzball encounter log (`Window 6`) and half-time
   menus aligned at game pitch and also excludes `pitched` windows from speaker splitting. Narrowing `UsesGamePitch` for
   `Window 0` centred `(256, 448, 4)` blitzball subtitles without affecting `Window 6` encounter logs is a small
   follow-up.
2. **Windows without an active TO record** (`g_MsgWindows[i] == 0` or `+0 == 0`): fall back to B274's text-only rule
   (only relevant to synthetic `--blitz-test-line` or before TO initializes a record).
3. **Shipped original-game data quirks:** `bika0300:45` in FR/SP/IT omits the leading `\n` inside `0x3002`, so both
   original FFX and FFXU treat its first wrapped line as a speaker; `bvmm0600:18` is unreachable cut text.

## Lua note
This work stayed in Rust (`message_text.rs`) and C# (`MessageView.cs`): speaker detection reads FFX's live TO message
record (`g_MsgWindows[window] + 8`) and raw unexpanded game bytes inside the native `TextCache` before Al Bhed and macro
expansion, and `MessageView` is the core C# subtitle renderer. No Lua mod or new Lua API was needed.

## Left in `.scratch/speaker-names-2/`
- Cited cropped contact/comparison sheets in `pics/crops/` (`fayth-en-4styles.png`, `party-en-4styles.png`,
  `former-misses-jp-Tinted.png`, `znkd05-*-sheet.png`, `fayth-*-sheet.png`, `luca22-jp-Tinted-sheet.png`) and run logs
  in `pics/logs/`.
- Census & audit scripts/outputs (`census_v2.py`, `census.txt`, `census.json`, `audit_scripts.py`,
  `audit_battle_and_wins.py`, `analyze_kinds.py`, `audit_all_langs.py`, `msg_kinds.json`, `btl_kinds.json`,
  `script_audit.json`, `all_langs_namesp.json`).
- Check/build/test/mutation/sweep logs (`clippy.log`, `native-test.log`, `native-build.log`, `check.log`, `editmode.log`,
  `mut-native.log`, `mut-native2.log`, `mut-editmode.log`, `unity-build.log`, `sweep.log`), `pics.sh`,
  `make_crops.py`, `make_summary_sheets.py`, `list_shots.py`, `PROMPT.md`, `STATE.md`, `REPORT.md`.

## Owner check
try in build NNN: in Remastered with Settings › Interface › Subtitle speaker set to Tinted, Badge, then Gold, play a
fayth conversation (Bevelle Chamber of the Fayth `bvyt13` or Dream Zanarkand `znkd05`/`znkd07`) and the Mt. Gagazet
cutscene (`mtgz02`, Window 1 subtitles) — verify the fayth's name and `mtgz02`'s Window 1 speakers appear on their own
styled speaker line above the dialogue (and stay inline in Legacy), while party lines, boxed tutorials, choices, and
route-map labels remain unchanged.
