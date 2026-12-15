land with follow-ups
reviewed head facf4e2ac

# B406 settings-descriptions: REVIEW

The implementer's head 197007b8f (work 875054f86) was merged with ffxu-dev first (1788a3199), and eleven review
commits sit on top. facf4e2ac is the head to land.

Seven of the 68 lines were not true as written and are changed; the other 61 hold. The 11 blank rows are right to
be blank. The allow-list test fails for a new row without a line. On screen (1920×1080 at UI 100% and 150%, and
Graphics at 2560×1080) no description overlaps or is clipped. The follow-ups are small.

## 1. Every line is true

### Changed (one commit each)

| Row | Was | Now | Why, from the code | Commit |
| --- | --- | --- | --- | --- |
| Audio › Movies | The sound of the full-screen movies (FMVs), their music included. | The soundtrack of a replacement movie from a pack or mod. The game's own movies ignore it. | The level only sets `MovieView.Volume`, the soundtrack of a replacement movie (`OptionsPanel.ApplyAudio`; `AudioReplacements`). The game's own movie is the native mix, and `ApplyGameVolumes` hands the native Music, Sound effects and Voice only. | 3ceb216ce |
| Interface › Minimap: room number | Shows the map's number and its area's short name beside the room map's place name. | Shows the map's number and room code (like Map 53 · ptkl10) beside the room map's place name. | `MapView.RoomNumberText(map, level)` gives "Map 53 · ptkl10". The second half is the room's level folder, a room code, not an area's name. | 50d0d1016 |
| Display › Cutscene width | How wide a cutscene picture is drawn on a wider window. Past it the strips are dimmed and blurred. | In cutscenes on a wider window, the side strips past this width are dimmed and blurred, not cut off. | The picture is drawn whole at the window's width; the cap only dims and blurs the strips past it (`Viewport`, class comment; `CutsceneCap`). | ac7ec453b |
| Graphics › Path detail | Generated relief, paving and small plants along the walkways of wooded rooms. | Adds relief and small plants between the stones to the game's paved paths. | `FloraPathDetail` bakes relief for the game's own paved and overgrown path materials and places plants in the paving joints. It makes no paving, and the paths are wherever a room has them. | 207173f97 |
| Game › Game speed | ... Timed mini-games drop to 1× while they run. | ... Most timed mini-games drop to 1× while they run. | Blitzball runs at the player's speed (B190; dev-tools.md). The lightning dodge keeps it too by default (`LightningDodgeAtOne` is false). | 118c21b16 |
| Game › Game folder | Choose another installed copy of the game. Only once the game has started. | Choose another copy of the game, used at the next start. Only once the game has started. | `SetupFlow.RequestChangeFolder` picks the folder for the next start and never restarts the running game. | 80e9b11cd |
| Mods › Lua mods | ... Off stops them all. | ... Off stops them all; On loads them again. | `ModRuntime.Tick` calls `TurnOn` when the setting is on again and the game has started; `TurnOn` calls `LoadAll`. This closes the question the report left open. | 35bed5e95 |

"..." stands for a first sentence that did not change.

### The rows the report calls unclear

- VSync: the line says only what VSync does and makes no claim about how it combines with Frame limit. True.
- Battle camera controls: `BattleCameraBar` steps through the cameras and back to Auto from its bar and by key. The
  line names "a small bar and a key" and leaves out the hover or click that opens the bar, as the report says.
- Anti-aliasing and Render scale: no cost is claimed, so none is invented.
- Game folder and Lua mods: see the table.

### Kept

The other 61 lines were read against the code they drive and hold. Not traced in depth: Game › KO'd fighters,
which matches what the ragdoll lanes describe but was not followed into the battle code.

Nits, kept as they are:

- Display › UI layout names the two ends of four choices (Full width to 16:9 box).
- Graphics › Underwater says "overlay" where a plainer word exists.
- Game › Flickering lights at normal speed opens with the row's own words.

## 2. Plain short words

- 68 lines. The longest is 100 characters, before and after the review. None is over 120 and none equals its label
  (both are tested).
- No line restates its label. Five use two or more of the label's words inside a full sentence: Flickering lights
  at normal speed, Cloister of Trials, Lightning dodge, Text language · restart, First person turns the leader.
- The 11 blank rows are right to be blank. Seven have a `SettingNote` right under them: Pause while minimized,
  Frame limit when unfocused, Ambient occlusion, High-detail field models, AP share, Sensor, Auto Tech Copy. Four
  are volume rows whose label says it all: Music, Sound effects, Voice, Music in the Esc menu.

## 3. The allow-list test

- It fails when a new row comes without a line. With a probe row added through `Choice(...)`, the test named
  "Display › Review probe" (5 run: 3 passed, 2 failed, both meant).
- `OptionsPanel.RowsForTest(page)` is `internal`. Its only callers are `OptionsPanelDescriptionsTests` and
  `SettingsChoiceGroupsTests`. Nothing in Runtime calls it, and it allocates only when called.
- One gap, now follow-up 1: the two Mods footer rows are built by hand in `ModRuntime.EnsureFooterRows`, outside
  the page stack. They have no line, and the test cannot see them.

## 4. On screen

No self-test shot every Settings page, so `--selftest-aspects --aspect-scene=settings` got `--settings-pages=A,B,...`
and one `ffx aspects: settings layout` line per page and size (9c2f66802). The line counts the rows and the
described ones and names any description label that overlaps its row or what follows it, or is clipped. A bad
label fails the run. The line is the layout dump this review reports from.

Three headless runs of a developer save on the test box, on facf4e2ac, all PASS (6, 6 and 1 pictures; no size
missed, none black, 0 layout errors):

| Size and UI scale | Pages | Rows / described | Most lines one wraps to | Bad |
| --- | --- | --- | --- | --- |
| 1920×1080, 100% | Display, Graphics, Audio, Game, Interface, Mods | 10/8, 25/22, 9/5, 17/14, 12/12, 5/3 | 1 on every page | 0 |
| 1920×1080, 150% | the same six | the same | 2 on Display, 1 elsewhere | 0 |
| 2560×1080, 100% | Graphics | 25/22 | 1 | 0 |

So no description overlaps or is clipped at any of the three. One Graphics line is not on screen in this state
(22 described of 23): it is one of Sharpness (AMD FSR 1, NVIDIA NIS) and Anime4K quality (Anime4K), which depend
on the chosen upscaler. I did not check which one the default shows.

The menu's title and its rail mark follow the page in every still. The first set of stills had both on Display,
the page Settings opened on, over every other page (the lead saw it). The tool had switched the body with
`Options.SetCategory` alone. It now takes the menu's own hook, `PauseView.SetCategoryForTest`, as the up and down
keys do, and the layout line logs the title and the rail: Display 0, Graphics 1, Audio 2, Game 3, Interface 5,
Mods 6 on all 13. The game menu is not at fault.

### Stills (13, retaken at facf4e2ac, for the lead: this reviewer did not look at them)

In `.scratch/settings-descriptions/stills/`:

- `ui100-1920x1080-settings-p0-1920x1080.png` Display
- `ui100-1920x1080-settings-p1-1920x1080.png` Graphics
- `ui100-1920x1080-settings-p2-1920x1080.png` Audio
- `ui100-1920x1080-settings-p3-1920x1080.png` Game
- `ui100-1920x1080-settings-p5-1920x1080.png` Interface
- `ui100-1920x1080-settings-p6-1920x1080.png` Mods
- `ui150-1920x1080-settings-p0-1920x1080.png` to `...-p6-1920x1080.png`: the same six pages at UI 150%
- `ui100-21x9-settings-p1-2560x1080.png` Graphics at 21:9

Each still is the top of its page. Graphics and Game are longer than the window at 150%, so their lower rows were
measured by the layout line but are not in the picture.

## 5. Review commits

| Commit | What |
| --- | --- |
| 50d0d1016 | Minimap: room number line names the room code, with a test that quotes the map's real text (it failed on the old line) |
| ac7ec453b | Cutscene width line: the picture stays whole |
| 207173f97 | Path detail line: the game's own paving |
| 3ceb216ce | Movies line: a replacement movie's soundtrack |
| 118c21b16 | Game speed line: most mini-games |
| 80e9b11cd | Game folder line: used at the next start |
| 35bed5e95 | Lua mods line: On loads them again |
| 9c2f66802 | `--settings-pages` and the layout line in `AspectShotsTest`, with its dev-tools.md entry |
| 78bb43aeb | The layout line did not compile (`IResolvedStyle` has no line height): one line is measured instead |
| 5aa02c820 | The layout line read the panel's y as growing up and named all 64 labels as overlapping. It grows down; fixed |
| facf4e2ac | The stills tool switched the body only, so the title and the rail stayed on the page Settings opened on. It now uses the menu's hook, and the layout line logs the title and the rail |

The six text-only fixes have no test of their own: the three guard tests (length, label, one label under the row)
cover them, and the commit body of each names the code it was read from.

## Checks (on facf4e2ac unless said)

| Command | Result |
| --- | --- |
| `tools/unity.sh check` | `FFXU compile ok`; 0 `error CS` lines |
| `tools/unity.sh test EditMode "OptionsPanel\|SettingsChoiceGroups\|MapFog\|PcSettings\|InterfaceScale\|Sensor\|QuitCodes\|SelfTestRetapGuard\|FloatSortGuard\|AllocationWindowsRuleTests\|UiOrderTests"` | 244 run: 243 passed, 0 failed, 0 inconclusive, 1 skipped; exit 0. Skipped: `SensorTests.KernelOverkillReadsTheMonsterRecordsStatOverkill`, as in the implementer's run |
| Same filter on 78bb43aeb and on 5aa02c820 (earlier heads) | 244 run: 243 passed, 0 failed, 0 inconclusive, 1 skipped; exit 0, both |
| `OptionsPanelDescriptionsTests` alone, fail-first: the implementer's lines plus the probe row and the new test | 5 run: 3 passed, 2 failed, both meant |
| `tools/native.sh build linux` and `install-unity linux` at the merge 1788a3199 | exit 0 and exit 0. No review commit touches native |
| `tools/unity.sh build linux64` | built at 78bb43aeb, 5aa02c820 and facf4e2ac |
| `tools/xleft.sh run --headless`, three runs (the command is in section 4) | all PASS; log-scan ok on all three |
| `python3 -I tools/check-privacy.py` before each commit | `privacy: clean` |

Evidence: `.scratch/settings-descriptions/review-evidence/` (fail-first result, compile and test log ends, the
test counts, and the layout lines copied from the run's output).

## Follow-ups

1. Mods footer rows (`Reload all mods`, `Mods folder`) have no line, and the allow-list test cannot see them. Give
   them the description slot under the footer buttons (a small layout change the brief left out), or list them
   where the test reads.
2. Audio › Movies does nothing for the game's own movies: their sound follows the native Music, Sound effects and
   Voice levels. The owner may want the row to reach them, or a plainer name. The line now says what the row does.
3. The stills show the top of each page only. A scrolled pass in the settings scene would picture the lower rows of
   Graphics and Game at 150%.
4. Game › KO'd fighters was not traced in depth.

## Left behind

`.build/player/linux64` (Mono, facf4e2ac) in this worktree, the stills and the evidence above. The run folder on
the test box is removed. No player, editor or process of this review is running.
