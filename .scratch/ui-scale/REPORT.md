ready 309217b21

# B273 ui-scale report

## What changed (29db30482, d5079780a, 309217b21)
- `UI/InterfaceScale.cs` is the only place that turns the saved `UiScale` (1 = "100%") into a panel scale:
  `Panel(s) = min(0.8 × Clamp(s), 1.3)`. `Clamp` keeps 30%-400%, and NaN, infinity or ≤0 give 100%.
  Old settings files (UiScale 1) still read "100%" and draw at 0.8× with no migration.
- The settings row is a semi-log slider (`PcMenuScaleRow`). 100% sits at 0.47 of the track. Stops are 5% below
  100%, 10% up to 200% and 25% above. Left/Right, the pad and the wheel step one stop and apply at once. A drag
  shows the value live and applies it on release.
- Fit: the panel is drawn at most 1.3 (the old 130%, the largest size checked). Larger settings are kept and
  labelled "400% (fits at 162%)". The Esc/Settings box grows to nearly the whole window above 106%
  (`pc-shell-large`). The 125% picture showed the old compact box cutting off "Quit to desktop".
- `--ui-scale=P` (150, 150% or 1.5) for runs. Docs: UI/README.md and dev-tools.md.

## Every reader and how it gets the scale
- `Ui.Awake` / `Ui.SetScale` → `InterfaceScale.Current` / `Panel(setting)`.
- `SkipFmvButton`, `SkipTutorialButton` → `InterfaceScale.Current`.
- `OptionsPanel` row → `InterfaceScale.Clamp`, then `Ui.SetScale`.
- `UserSettings.Clamp` → `InterfaceScale.Clamp`.
- `BugReports` → `Percent` and `Panel`.
- Self-tests (Shop, GameStopped, Overdrive, Blitz, Tutorial, Portrait, PcMenuBench, AutosaveChocobo) set the
  setting and go through `SetScale`.
- Not scaled, as before: F9/F12 (`DevPanelScale`), loading screen, setup flow, mod panels.

## Tests
- `unity.sh check`: ok.
- EditMode "InterfaceScaleTests|PcSettingsTests|PcMenuTests|FieldMenuBackdropTests": 105/105. There are 24
  InterfaceScale cases covering the base, the old file, the clamp, the slider ends/monotonic/stops/snap, steps,
  the cap, parse, and the live row with the large box.
- Without the change (Base 1, old 0.8-1.3 clamp, linear slider): 20 of 24 fail. The 4 NaN/inf/0/-1 guard cases
  pass in both versions.

## Pictures (looked at; devsave 7, headless x-boss; all runs exit 0, log-scan 0 exceptions)
- `.scratch/ui-scale/pics/` covers ux (Esc menu, every Settings page, choice-0) and battle at 30/100/400 for
  1920×1080 and 3440×1440 (400% from the build before the box fix).
- `pics2/` covers 400% at 1280×720, 1920×1080 and 3440×1440 with the fix, plus 125%.
- `pics3/` covers 110% and 125% with the final threshold.
- `old-vs-new-*.png` sets 125% (the old 100%) beside the new 100%. `r3-110-125-*.png` shows the final box.
- At 30% everything is tiny but drawn, with nothing broken. At 400% on 1280×720 all Esc rows and the Settings
  rail fit, the page scrolls, and battle fits.

## Sweep
`tools/xleft.sh sweep 7 15 27` on x-left (309217b21): 3/3 PASS, 3 exact map/update matches.

## Owner check
Settings › Interface › Interface scale: a new 100% should look smaller than build 150. Drag the slider and check
it snaps to 5% steps below 100% and 10% steps above, and that the size changes when you let go. Use Left/Right
and the pad. At 400% the label reads "(fits at 162%)" and the Esc menu fills the window with every row
visible. At 30% everything is very small but usable.

## For the reviewer
The 1.3 cap is my call: above it the menus (sized against 1280×720) leave the screen. Settings 165%-400% all
draw the same. Left in .scratch/ui-scale: pics*, logs, scripts.
