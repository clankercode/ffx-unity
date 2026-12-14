land with follow-ups
reviewed head 23cc0fded

## Findings

1. **Message census & false catches (`KeyHintRows.Parse`) — BLOCKER, fixed in `0c965cf7f`.**
   Scanned every text table FFXU reads (`ffxu_editor_call` `text.documents`/`text.document`: scene, battle, menu,
   macrodic, kernel) across all 8 installed languages (3,829 documents, 193,037 lines; English: 458 docs, 23,463 lines,
   219 containing `{0b:`), including last pages of `{01}`-split multi-page messages.
   - Before fix: `KeyHintRows.Parse` falsely caught 2 Japanese tutorial/blitzball sentences (`scene:bltz0005 #142` and
     `menu:menumain #9`, where a particle directly follows `{0b:xx}` with no separator) and 2 Jecht Shot button-only
     QTE prompts with empty words (`scene:swin0000 #69`, `scene:swin0200 #94` in `de`/`it`/`kr`). It also kept the
     leading colon/separator separated by 10 pt from the keycap badge, and allocated `List<Line>` + `StringBuilder` on
     every call even for messages with no `{0b:` token.
   - After fix (`0c965cf7f`): requires a separator (`:`, `：`, space, tab, full-width space) and non-empty words after
     `{0b:xx}`, strips the leading separator from `Line.Words`, and short-circuits non-`{0b:` strings with 0 B
     allocated.
   - **Matched windows after fix (33 distinct scene windows across all 8 languages; 0 battle, 0 menu, 0 macro, 0
     multi-page last pages, 0 false catches):**
     - English (30 scene): `bjyt0200 #15`, `cdsp0000 #107`, `mtgz0700 #0`, `swin0000 #54`, `bjyt0400 #27`,
       `bjyt0600 #0`, `bjyt0700 #0`, `cdsp0700 #0/#1`, `hiku0000 #116/#117`, `hiku2000 #17/#18`, `hiku2100 #0`,
       `kino0000 #97/#98`, `kino0100 #0/#27/#28`, `kino0500 #57/#58`, `klyt0900 #24/#25`, `lchb1300 #172`,
       `nagi0000 #37`, `nagi0500 #25/#26`, `open0100 #3`, `sins0400 #36/#37`.
     - Other languages: `jp` 28, `fr` 0, `es` 31, `de` 32, `it` 29, `kr` 21, `ch` 28 (the 3 additional scene windows
       matched in `de`/`es`/`it` are `dome0100 #30`, `zkrn0100 #0`, `zkrn0300 #10`, all genuine warp/direction
       key-hint blocks). Zero sentences, choice lists, tutorials, name entry, Blitzball, or Al Bhed windows matched;
       windows with `{0b:xx}` inside a sentence stay unchanged rich text.

2. **Block visuals, color, panel decision, placement, Classic look, lifecycle & cost (`MessageView.cs` + `ffxu.uss`) — BLOCKER, fixed in `11001dd93`.**
   - **Pitch-black words in bare heavy windows:** opening `.scratch/xleft/swim-hint-keyboard.png` revealed the words
     rendered near-black (`rgba(4,8,12,0.94)`) over dark Baaj water because `.message-bare.message-heavy Label` styles
     stroke labels dark and key-hint word labels had no sibling `.message-fill` overlay for white `#fbfbf6` glyphs.
     Fixed by wrapping each word row with a stroke label + sibling `.message-fill` shown when `Heavy` is true (and
     hiding `Keys` in `HideBareTextForTest`).
   - **Panel decision:** keeping `kind=1` key-hint windows plateless (bare) matches the game's `yiWindowDrawPop` window
     and lane B184's rule against dark boxes behind bare prompts; with the white outside-stroked words beside the
     bordered `.message-key` keycaps, the block reads clearly over dark water and bright scenes alike without adding
     boxes to field prompts.
   - **Bottom-right margin & placement:** `bjyt02 #15` (`kind=1`, `anchor=0`, `pos=(400,400)`) ran through
     `AnchorBorderless` (designed for 2D route-map labels), clamping to `0 px` from the bottom edge and sitting 279 pt
     from the right at 16:9 (546 pt at 21:9). Added `MessageView.AnchorKeyHint` with `KeyHintMargin = 28f` (matching
     `.intro-skip-hint`), anchoring bottom-right hints (`x >= 320 && y >= 300`) cleanly bottom-right across 16:9, 21:9,
     4:3, 1280×720, 1920×1080, and Interface scale 100%–162%, and clamping other key hints by 28 pt. Clear of B349
     `hud-overlaps` pieces (minimap/boosters top-right, capture/encounters left, skip buttons bottom-left, battle
     party battle-only).
   - **Classic look & row spacing:** added `.message-keys-classic .message-key` (square, white glyph, Classic blue-grey
     border, toggled live from `LiveLook.Classic`), `min-width: 30px` on `.message-key`, and 4 px vertical row gap.
   - **30 Hz rebuild & allocation storm:** `Window.SetKeyHint` used `ReferenceEquals(raw, _keyRaw)` while
     `FfxGame.MessageText` returns a fresh `string` every game update, so every open window re-parsed `KeyHintRows` and
     tore down/rebuilt all badge `Label`s 30×/s. Fixed with `string.Equals(..., StringComparison.Ordinal)`, `HideNow()`
     reset, `Tick` refresh for `ButtonGlyphs.Version` and `LiveLook.Classic`, and running `SyncKeyStyle` after
     `SetBare`/`SyncBand`/`SyncSubtitleScale`. Idle field allocation remains 0 B.

3. **Seven FFXU hint lines — BLOCKER (stale on device/binding change), fixed in `dca4b4e5b`.**
   - `EquipmentModel.ChangeKey` and `ExtraStyledPage.Key` (Aeons ×2) omitted `ButtonGlyphs.Version`, so Equipment and
     Aeons footers never redrew on a device or binding change.
   - `ArenaPage.ApplyWire` checked `_lastTextVer` only and missed `ButtonGlyphs.Version` changes when `textVersion` was
     unchanged.
   - `SphereGridView.PopulateInspectorCard` still hardcoded `"[Z/□] "` on `_btnSweep` (and `ComputePreviewKey` omitted
     `ButtonGlyphs.Version`).
   - All seven hint lines (`SphereGridView` ×2 + `_btnSweep`, `AbilitiesModel`, `EquipmentModel`, `ExtraMenusModel` ×2,
     `ArenaPage`) now use the right `ButtonGlyphs` keys for keyboard/Xbox/PlayStation/rebound controls and redraw on
     device or binding changes.

4. **Self-test screenshot frame-shift — fixed in `23cc0fded`.**
   - `SwimHintSelfTest.CaptureDevices` called `ButtonGlyphs.UseForTest` / `LiveLook.Set` on the same frame as
     `ScreenCapture.CaptureScreenshot`, shifting each picture's device/look into the preceding filename. Fixed by
     waiting one frame after `CaptureScreenshot` before advancing.

## Fixes (with commits & failing-first tests)

- `a2f4210ce`: merged `ffxu-dev` into `lane/swim-hint` (rebuilt and installed native plugin).
- `0c965cf7f`: tightened `KeyHintRows.Parse` (red `B7WDusEG.xml` -> green `LUD6EMRT.xml`, 7/7).
- `11001dd93`: `MessageView` heavy white fill, `AnchorKeyHint` 28 pt corner margin, Classic badges, value cache,
  `HideNow` reset, `Tick` refresh (red `4Y8tTc2H.xml` -> green `tTpy4QUc.xml`, 13/13).
- `dca4b4e5b`: `ButtonGlyphs.Version` in Equipment, Aeons (`ExtraStyledPage`), Arena, and Sphere Grid `_btnSweep`
  (red `LkqcAIxC.xml` -> green `s1LryVdA.xml`, 14/14).
- `6b09524ba`: extended `SwimHintSelfTest` to assert white `.message-fill`, 20–40 pt corner margins, and Classic shot.
- `013786294`: wrapped two `MessageView.cs` comments under 120 chars (`MessagePagesTests`).
- `23cc0fded`: wait one frame after `CaptureScreenshot` before switching device/look in `SwimHintSelfTest`.

## Checks

- `tools/unity.sh check`: compile ok (at `013786294` and `23cc0fded`).
- `tools/unity.sh test EditMode "ButtonCodes|ButtonPrompt|Hint|Hud|Swim|KeyHint|MessagePages|MessageView|SphereGrid|Abilities|Equipment|ExtraMenus|Arena"`:
  270/270 passed (`unity-EditMode.O5OvWBrV.xml`, exit 0).
- Live swim-hint (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/swim-hint-review`, `--host x-boss --headless`, `--devsave=104`,
  `23cc0fded`, log `20261215-035045-2899476.log`): PASS, exit 0 (`fillOk=True marginOk=True`, `panel=(1443.8,795.0,128.8x77.5)`
  in `1600x900`). Opened and verified all four PNGs in `.scratch/swim-hint/review-shots/swim-hint/`:
  `swim-hint-keyboard.png` (`Z`/`X`), `swim-hint-xbox.png` (`X`/`A`), `swim-hint-playstation.png` (`□`/`×`), and
  `swim-hint-classic.png` (square Classic `Z`/`X`), all crisp white outside-stroked text, left-aligned, clean bottom-right margin.
- Live menu hint lines (`--devsave=82`, `--host x-boss --headless`, `013786294`): Abilities (`20261215-034645-2806620`,
  PASS), Equipment (`20261215-034713-2817656`, PASS), Aeons (`20261215-034737-2826308`, PASS), Help (`20261215-034806-2836841`,
  PASS), Monster Arena unlocked (`20261215-034909-2860678`, PASS), Sphere Grid (`20261215-034826-2844326`, PASS). Opened
  and visually verified screenshots of each page's footer hint in `.scratch/swim-hint/review-shots/`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/swim-hint-review tools/xleft.sh --host x-left sweep 7 15 27`:
  3/3 PASS, 3 exact map/update matches, 3/3 within 12/255 (means 9.263, 6.888, 6.681; exit 0).
- Cleaned both boxes (`--host x-left clean --all`, `--host x-boss clean --all`); `python3 -I tools/check-privacy.py` clean.
- Left in `.scratch/swim-hint/review-shots/`: cited live screenshots from the review runs (untracked).

## Follow-ups

- `AnywhereLoadView` static key/pad hint arrays and ~12 menu views with `[Esc] Close` bracket-style help lines (already
  noted in `REPORT.md`).
- Equipment page's top member-strip buttons still label their shoulder arrows `L1` / `R1` on keyboard (noticed while
  inspecting `equipment/01-slots-remastered.png`).
- French (`fr`) places the words before `{0b:xx}` (`<action> : {0b:xx}`), and German `bjyt0200 #15` opens with blue
  `{0a:52}`, so those stay rich text rather than badge blocks (no false catch).

## Owner check

Swim in Baaj (`bjyt02`): the bottom-right swim hint is a left-aligned block of key badges (`Z` / `X`, or your pad /
rebound keys) with crisp white outlined labels (`Surface` / `Dive`), tidy corner margin, and matching Classic look on
F7; Equipment, Aeons, Abilities, Sphere Grid, and Arena/Help footers show your current device's keys and update live
when switching between keyboard and pad.
