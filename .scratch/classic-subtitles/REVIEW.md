review classic-subtitles: land
3d4914fa

**Findings and fixes**: none (no runtime or test bugs; no code commits added).

**Reviewed**:
1. **No remaining look gates**: grepped `RemasteredLook`, `LiveLook`, `Classic` across `Runtime/UI/` (55 non-SelfTest files), `Runtime/UI/Resources/*.uss`, `Runtime/Modding/`, `docs/modding.md` and `native/`. `MessageView.cs` (`HeavyStyle`, `BandRule`, `BandWanted`, `BareNameGap`) is look-free; only `BareStyleForTest()` (`:150`) logs the look and `:1746` reads `StateView3D.ClassicCamera` (shared camera). Battle subtitles, `BattleStatusLine`, tutorials, name lines, `BandTexture`, `WindowFade`, `SafeArea`, font/panel scaling (`Ui.cs`, `ffxu.uss`) and `OptionsPanel.cs:409-416` ("Subtitle background") are look-free. `MessageSkip.cs` "Classic" is the skip-speed setting; other `Runtime/UI/` hits are unrelated HUD/menu/save-book views.
2. **`LiveLook.Changed` removal safe**: `OnLook` only called `SyncBands()` and `Place()` for `BareNameGap`. `OptionsPanel.cs:415` still calls `SyncBands()` on toggle; `#battle-party` geometry changes re-place via `GeometryChangedEvent` (`MessageView.cs:100`, built after `Battle` in `Ui.cs:264-270`). No other static subscriptions exist, so dropping `Dispose()` leaks nothing. `Ui.InstallFonts` (`:348-370`) and `LoadCjkFonts` (`:374-399`) load `Lato-Bold`, `Lato-Semibold` and CJK fallbacks unconditionally in Classic.
3. **Self-test safe**: `BlitzSelfTest` runs only under `--selftest-blitz` (`:135`). `OtherLook` (`:747-786`) exits early when `_shots == null`, look is pinned, or no bare line is shown, and restores look, pause and `HideBareTextForTest(false)` in `finally` on every path.
4. **Tests**: `BlitzTests.cs` (`MessageViewBareTests`) tests the new look-free rules, band on/off, reused windows, `<mark>` stripping, F7 mid-line, and 0 B/frame GC over 240 `Tick` frames per look (with a 64 KiB planted-allocation check).

**Checks**:
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Message|Subtitle|MsgSkip|LiveLook|TutorialText|Blitz"`: `126/126` passed, 0 failed, 0 skipped (22/22 `MessageViewBareTests`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- `tools/xleft.sh sweep 7 15 27`: not re-run (no runtime edits; lane `logs/sweep-final.log`: 3/3 PASS, 0 px in bottom fifth).

**Owner check**: in Classic, a voiced cutscene and battle line show bold subtitles with outside stroke (same as Remastered); F7 mid-line changes nothing; Settings › Interface › "Subtitle background" toggles the band in Classic too.

**Follow-ups**:
- Lead: update `docs/lanes/OWNER-CHECKS.md:1322-1324`, `:1483-1484`.
- Non-blocking: `MessageView.cs:1645` stale comment; `BlitzSelfTest.cs:918-920` samples `gcLast` before warm-up `yield return null`.
