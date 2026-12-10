ready 3d4914fa

**Cause and fix** (checked at b80d8eb9; ffxu-dev merged again since, docs only)
- `Runtime/UI/MessageView.cs:955` `HeavyStyle`, `:948` `BandRule`, `:274` `BareNameGap` ended in
  `RemasteredLook()`. Now every bare line is bold (`:1486-1494`), the band follows the setting alone (`:988`),
  the name gap is 6 in both looks (`:1755`).
- `:101`: the `LiveLook.Changed` listener, `OnLook` and `Dispose` are gone: the view no longer reads the look,
  so F7 restyles nothing. `Ui.cs:1128` drops `Messages?.Dispose()`.
- `ffxu.uss:273-300`: comments, dead B184 rule removed. Comment-only: `Ui.cs:52`, `OptionsPanel.cs:407`,
  `UserSettings.cs:260`, `dev-tools.md:1289`.

**Other places by look**: only `MessageView.cs` had look gates; checked, already the same: battle subtitle
position, band texture, USS classes, setting and row, `docs/modding.md`. Lead: `OWNER-CHECKS.md:1322`,
`:1483-1484` say Remastered only.

**Tests** (`BlitzTests.cs`): 7 rewritten; new `:1044` (style line equal, band off and on), `:1098` (F7: equal
at once; 240 ticks, line up, 0 B each look).

**Checks**
- Check ok, build ok, EditMode `Message|Subtitle|MsgSkip|LiveLook|TutorialText` 99/99, 22 bare tests;
  `logs/final-*.log`.
- Style line per look (`logs/style-table.txt`). Before: Remastered `name-gap 6 | heavy yes font bold stroke
  3.5px fill yes`, Classic `name-gap 0 | heavy no font semibold stroke 2px fill no`; 0 of 13 lines
  (devsave 22), 0 of 4 battle lines (devsave 7) matched. After, and on the merged player: 13 of 13,
  7 of 7 (band on), 4 of 4, 2 of 2.
- Held-line glyph pixels (`logs/glyph-table.txt`): 6688 = 6688 (before 6688 vs 7244).

**Cost** (x-left GPU, exclusive, devsave 7, line up, band off, mean of 2; `logs/cost-table.txt`), ms, mean/p95:
- Classic, before: main 2.598/4.050, render 0.660/0.907, GPU 1.5289/1.5515; after: 2.612/4.085,
  0.668/0.924, 1.5284/1.5522.
- Remastered, before: 3.519/5.077, 1.054/1.436, 2.834/3.686; after: 3.530/5.083, 1.052/1.440, 2.836/3.707.
- `GPU during the run:` Classic others 0.6% on average, 1.2-1.3% at most, GPU busy 39-42%, shader clock
  800-800 MHz; Remastered others 0.4-0.5%, 1.1-1.2% at most, GPU busy 56-58%.
- GC 0 B/frame (EditMode); live `gc` 314-325 B/frame before and after is the self-test's strings.

**Sweep** `7 15 27` (x-left, Classic): 3/3 PASS, 3 exact; median/worst before 6.896/9.370, after 6.888/9.183,
final 6.893/9.180 (7: 9.180, 15: 6.893, 27: 6.681). No save shows a subtitle: 0 px changed in the bottom
fifth (`logs/sweep-compare-before-final.txt`).

**Pictures** (not opened): `pictures/before/20261210-142220-2289947/` against
`pictures/final/cut22-20261210-144220-2869462/`: `000-size-1280x720-{remastered,classic}.png`; there
`003-bare.png`, `004-bare-classic.png` (F7); `final/band22-*/000-*`; `final/battle7-*/000-*`.

**Owner check**: in Classic, a voiced cutscene and a battle line: bold subtitles, stroke outside, as in
Remastered; F7 during a line changes nothing; Subtitle background shows the band.

**Left**: `REPORT.md`, `logs/`, `pictures/`, `sweep-*/`, scripts.
