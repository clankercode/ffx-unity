ready e73234d7

# B184 subtitle-look

## Line kinds that got the band (all through MessageView.Render → IsBare → SetBare/SyncBand)
- Cutscene subtitles (win 0, kind 1, anchor 4; luca01 "Datto…").
- Examine prompts, movie subtitles, and borderless route labels (kind 1/2 with no rows).
- Blitzball name tags and the encounter log (kinds 1/2, B154).
- Battle subtitles (win 0, kind 1: the tutorial lines and the bosses' talk). Before this lane they had the teal plate; now they are bare as well.
- The test line from `ShowForTest(bare)`.

## Fix
- `Runtime/UI/MessageView.cs:684` IsBare now includes battle, so battle lines keep B47's place.
- `MessageView.cs:710-712`: `BandRule` gives a band only when the setting is on and the look is not Classic.
- `MessageView.cs:696`: `--subtitle-background=on|off` overrides the setting for one run.
- `MessageView.cs:1152`: bare text uses the subtitle font.
- `Runtime/UI/Ui.cs:52,326`: loads `SubtitleFont` (Lato Semibold), with the CJK families' Bold faces as fallbacks, then the regular fallbacks.
- `ffxu.uss:223` `.message-bare Label`: text `#f6f6f0`, a 2 px dark outline, and a 1/2/3 px shadow.
- `OptionsPanel.cs:405` and `UserSettings.cs:252`: Settings › Interface › "Subtitle background", off by default.
- Classic draws no band; Classic's text style is unchanged except for the semibold face.

## Font
Lato Semibold (`Runtime/UI/Resources/Lato-Semibold.ttf`), SIL OFL 1.1, under the existing `Lato-LICENSE.txt`. It is listed in THIRD-PARTY-NOTICES.md.

## Pictures (.scratch/subtitle-look/)
- `before/` and `after/` each have luca01, dark-bvyt04, and jp-luca01: 1920×1080 Remastered and Classic, plus 2560×1080 Remastered.
- `after/` also has battle-garuda at the same three sizes.
- `before/battle-besaid-1920x1080-remastered-ui-small.png` is the battle "before", taken from lane ui-small's landed evidence. The `--old-battle-subtitle` re-run failed twice: a field tutorial window stays up on devsave 7.

## Checks
- `unity.sh check`: compile OK.
- `test EditMode "Message|Subtitle|Text|Ui"`: 271/270/0/1 skipped. After the review: 273/272/0/1.
- `xleft.sh sweep 7 15 27` on x-left: 3/3 PASS, map/update exact, worst mean 9.38/255.
- Privacy: clean.

## Cost
Dark room bvyt04 with the test line up, 15 s per mode, hidden on x-boss (iGPU), ms mean/p95:

| | main-thread work | render thread | GPU |
|---|---|---|---|
| Clear (default) | 1.50 / 2.78 | 0.34 / 0.48 | 0.44 / 0.63 |
| Band (setting on) | 1.75 / 3.40 | 0.37 / 0.54 | 0.50 / 0.68 |
| No line (same runs) | 1.65-1.79 / 2.94-3.11 | 0.31-0.34 / 0.48-0.49 | 0.35-0.40 / 0.50-0.56 |

The clear line costs no measurable main-thread or render work. The difference from the band is within run noise, apart from about +0.05 ms of GPU.

The cost runs exited rc=1 only because the test sat for 20 s with no state change after the measure; the numbers were already logged.

## Review
Opus medium review: land with follow-ups.
- e73234d7 fixed two things: the subtitle fonts are now destroyed with the UI, and the band tests restore the setting.
- Follow-ups (in REVIEW.md):
  1. The menu warm-up doesn't prewarm the semibold glyphs.
  2. Battle kind-2 windows are also bare now.
  3. `--subtitle-background` is not in the combined settings view.
  4. Classic also uses the semibold face.

## Owner check
Subtitles and similar lines are now clear semibold text with a thin dark outline and shadow, and no dark band behind them. This covers cutscenes, examine prompts, blitzball, and battle tutorial and boss lines. Try the luca01 cutscene ("Datto…"), a dark room (Bevelle), Japanese text, and the first Besaid battle tutorial.

If you want the old band back, turn on Settings › Interface › "Subtitle background" (Remastered only).

Is the text readable on bright and dark scenes, and should Classic keep the regular weight?
