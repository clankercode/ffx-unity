# Review of B184 subtitle-look (medium effort)

Verdict: **land with follow-ups**

Reviewed `git diff d46ffc96..HEAD` (25c183fd, f4073741). Review fixes: **e73234d7**.

## Findings

Fixed:

1. **Font leak** in `Runtime/UI/Ui.cs:956-983` (`OnDestroy`). `_subtitleFont` (Lato Semibold) and the CJK Bold
   faces in `_subtitleFallbacks` were created but never destroyed. Only `_textFont` and `_fontFallbacks` were.
   Each Ui rebuild leaked two or more FontAssets and their atlases. Fix: destroy both. `_subtitleFallbacks` also
   holds the regular fallbacks (added by `AddRange` at Ui.cs:355), so the fix skips those to avoid a double
   Destroy. (e73234d7)
2. **Test state leak** in `Tests/EditMode/BlitzTests.cs:494/526`. `ABareLineHasNoBandByDefault` and
   `BareBandFollowsTheLookWithoutAWindowUpdate` set `UserSettings.Current.SubtitleBackground` and never restored
   it. `BareBandFollowsTheLook…` left it `true`, which turns the band on for every later test in the run. Both
   tests now save the value and restore it in `finally`. (e73234d7)

Checked, no change needed:

- **Missing fonts**: `SubtitleFont` defaults to `StyleKeyword.Null` (Ui.cs:52). If Lato-Semibold, or Lato-Regular
  before it, is missing, bare lines inherit the root face. No null dereference.
- **SetBare resets the font**: MessageView.cs:1152 sets `StyleKeyword.Null` when a window stops being bare.
  `HideNow` goes through `SetBare(false)`, so a reused window never keeps the semibold face.
- **SyncBand on a live toggle**: OptionsPanel.cs:410 calls `Messages.SyncBands()`, and every Render also calls
  `w.SyncBand()`. The new test confirms that on and off take effect at once. The CLI pin blocks a toggle and the
  row shows the command-line override.
- **CJK fallback order**: each family's Bold face comes first, then every Regular face (Ui.cs:346-357). Text
  falls back from Semibold to a CJK Bold face to a CJK Regular face. The order is fine.
- **Battle placement**: `IsBorderlessLabel` still excludes battle, so battle subtitles keep `FramePlacement →
  Rect` (B47 TO rect) and `ClearObstacle` (party panel) at MessageView.cs:1336. `tight = Bare || …`
  (MessageView.cs:1226) makes a bare battle line as wide as its text. With anchor 4 (centre) it stays centred on
  the TO rect, and a narrower box can only clear the party panel more easily. `GameVerticalPadding` is used only
  for pitched (non-battle) windows, so the `bare` padding change has no effect in battle.
- **IL2CPP / C# 9**: `or` patterns in a switch expression, `bool?` static readonly, and no reflection or
  generics over value types. Safe.
- Lato Semibold is the OFL Lato 2.0 file (fc-query: weight 180, "Lato Semibold"). Its .meta matches
  Lato-Regular's apart from the guid. THIRD-PARTY-NOTICES is updated.

Follow-ups (not blocking):

- **F1** `Ui.cs:477`: `Pause.WarmUp` adds the ASCII glyphs only to `_textFont`, so the Semibold dynamic atlas
  fills on the first bare line, which may hitch once. Warming `_subtitleFont` with the same string would avoid
  that. Check it against the lane's `cost subtitle-*` numbers.
- **F2** `MessageView.cs:684`: `IsBare` now makes battle **kind 2** windows bare as well as the kind 1 subtitles.
  I found no battle kind 2 window in the code, and the lane's battle pictures only cover the Garuda tutorial
  (kind 1). Watch for kind 2 in the sweep.
- **F3** `--subtitle-background` is read in `MessageView.SubtitleBackgroundArg`, not in
  `UserSettings.WithOverrides` like the other settings, so `UserSettings.Effective()` does not reflect it. This
  is harmless today.
- **F4** The Semibold face also applies in Classic. The brief's "Classic stays the game's own text" is about the
  band, which Classic never draws, and Semibold is closer to the game's text. Ask the owner if this matters.
- **F5** The brief's deliverables are still in progress on the lane's side: REPORT.md is not written yet, the
  after pictures were still running (`after-shots.sh`, chain PID 2323670), and the before set has 12 pictures.
  The sweep status reads `rc=0`. The lane must finish these before landing.

## Checks (after the fixes, on e73234d7's tree)

- `free -g`: 30 GB available.
- `tools/unity.sh check`: **FFXU compile ok**, rc 0.
- `tools/unity.sh test EditMode "Message|Subtitle|Text|Ui"`: **273 total, 272 passed, 0 failed, 1 skipped**
  (`TextEditorTests.NativeSceneLineSavesSearchesAndRevertsWhenTheGameIsPresent`, ignored without the game).
  Passed: `ABareLineHasNoBandByDefault`, `BareBandFollowsTheLookWithoutAWindowUpdate`,
  `SubtitleBackgroundIsOffByDefaultAndOnlyInRemastered`.
- `python3 -I tools/check-privacy.py`: clean.
