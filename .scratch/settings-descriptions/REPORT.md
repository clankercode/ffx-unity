ready 875054f86

# B406 settings-descriptions: REPORT

## What was built

A description line under 68 Settings rows, in the slot B397 added (the `description:` argument of `Choice`,
`ChoiceRow`, `Audio`, `ScaleRow`, `SubtitleScaleRow`): Display 8, Graphics 23, Audio 5, Game 14, Controls header
rows 3, Interface 12 (one of them B397's), Mods top rows 3. Eleven rows stay blank; each has its reason below.
The longest line is 100 characters. No label and no layout changed. Every sentence was written from the code its
row drives.

## Rows whose effect was unclear from the code

| Row | What the code did not settle, and what the line says instead |
| --- | --- |
| Display › VSync | How VSync and Frame limit combine is Unity's rule and was not read. The line says only that VSync waits for the monitor's refresh, which avoids tearing. |
| Graphics › Path detail | What `FloraPathDetail` adds, and which rooms get it, is data-driven. The line says "relief, paving and small plants along the walkways of wooded rooms". |
| Game › Battle camera controls | The bar opens from an indicator on hover or click; the line names "a small bar and a key" and leaves the gesture out. |
| Game › Game folder | "Only once the game has started" is read from `FolderChangeAvailable`; the folder picker was not run. |
| Mods › Lua mods | Off unloads every mod at once (`ModRuntime.TurnOff()`). When On loads them again was not run, so the line says only that Off stops them all. |
| Graphics › Anti-aliasing, Graphics › Render scale | No cost claim: the code has none per anti-aliasing mode, and no document measures Render scale below 100%. |

## Every row, per page

### Display

| Row | Description, or why blank |
| --- | --- |
| Resolution | The window's size in Windowed mode. Current keeps the size it opens at; a hand resize is saved. |
| Window mode | Borderless, Windowed or Fullscreen (exclusive needs Windows). F11 switches Windowed and Borderless. |
| Monitor | The monitor the game window is placed on. |
| VSync | Waits for the monitor's refresh before showing a frame, which avoids screen tearing. |
| Frame limit | The frame rate cap while the window is in front. Behind other windows, Save power caps it lower. |
| In the background | Save power lowers FFXU's frame rate when minimized or behind another window; the game keeps running. |
| Pause while minimized | **blank**: a note right under the row says what it pauses |
| Frame limit when unfocused | **blank**: a note right under the row says what it caps |
| Cutscene width | How wide a cutscene picture is drawn on a wider window. Past it the strips are dimmed and blurred. |
| UI layout | How wide the interface spreads on an ultrawide window: to its corners, or inside a centred 16:9 box. |

### Graphics

| Row | Description, or why blank |
| --- | --- |
| Look | The whole picture: FFXU's Remastered look, or the original game's (Classic). F7 switches it too. |
| Render scale | The resolution the game renders at; below 100% it is stretched or upscaled to fill the window. |
| Glow | The game's own glow effect, which makes bright parts of the picture bloom. |
| Pyreflies | What a fiend's death releases: FFXU's smoke-like pyreflies, or the game's own. Only in Remastered. |
| Foliage | Wind in the plants, light through the leaves and generated grass; Low has less. Only in Remastered. |
| Vines | Generated hanging and climbing vines in wooded rooms. Only in Remastered. |
| Path detail | Generated relief, paving and small plants along the walkways of wooded rooms. Only in Remastered. |
| Shadows | Real-time shadows of characters, fiends and props. High is sharper and costs more. Remastered only. |
| Ambient occlusion | **blank**: a note right under the row says what it draws and what it costs |
| Underwater | The picture under water: FFXU's clear or moody overlay, or the game's own (Off). Only in Remastered. |
| Falling water | Remastered draws waterfalls smoothly; Classic as the game does, in steps that show most above 1×. |
| Water | The game's water: as it was, clear by depth, or clear with real reflections. Remastered only. |
| Smooth hands | Smooths characters' hands and fingers by subdividing their meshes. Only in Remastered. |
| High-detail field models | **blank**: a note right under the row says what it uses and what stays rigid |
| Yuna | Yuna's model in the field, in battle and in menus: her FFX outfit or her FFX-2 Gunner outfit. |
| Rikku | Rikku's model in the field, in battle and in menus: her FFX outfit or her FFX-2 Thief outfit. |
| Brightness | Brightens or darkens the whole picture, from 50% to 150%. |
| Anti-aliasing | Smooths the jagged edges of the 3D picture, never of text or movies. Only in Remastered. |
| Upscaler | How a movie, or the game under 100% Render scale, is fitted to the window (see Apply to). |
| Sharpness | Edge sharpening of AMD FSR 1 and NVIDIA NIS. |
| Anime4K quality | Which Anime4K network is used: Fast is the lighter one, Quality the heavier. |
| Apply to | Where the upscaler is used: movies only, or the game as well when Render scale is below 100%. |
| Skip FMV button | Shows a Skip FMV button in the lower left while a movie plays, once the mouse moves. |
| Skip cutscene button | Shows a Skip cutscene button over in-engine cutscenes after 4 s, while the mouse moves. |
| 60 fps movies | Generates in-between frames so the 30 fps movies play at 60. Remastered only, at 1× speed. |

### Audio

| Row | Description, or why blank |
| --- | --- |
| Master | Scales every other volume. Its speaker button mutes all sound. |
| Music | **blank**: the label says it all: the music volume |
| Sound effects | **blank**: the label says it all: the sound effects volume |
| Voice | **blank**: the label says it all: the voices volume |
| Movies | The sound of the full-screen movies (FMVs), their music included. |
| Background volume | How loud everything is while another window is in front of the game. |
| Music speed | Normal plays music in real time at every game speed; Game speed stretches it along with the game. |
| Ambience speed | Normal plays the room's ambience in real time at every game speed; Game speed follows the game. |
| Music in the Esc menu | **blank**: the label says it all, and the note under the rows says more |

### Game

| Row | Description, or why blank |
| --- | --- |
| Game speed | How fast the game runs, from ¼× to 16×. Timed mini-games drop to 1× while they run. |
| Flickering lights at normal speed | Flickering lights and flashing waterfalls (a short list) animate at 1× whatever the game speed. |
| KO'd fighters | How a knocked-out fighter falls: as a physics ragdoll, or as the game animates it. Remastered only. |
| Battle camera controls | In battle, a small bar and a key step through the battle's cameras and back to Auto. |
| AP share | **blank**: a note right under the row says what it gives |
| Sensor | **blank**: a note right under the row says what it shows |
| Item pickups | What a chest gives shows as a toast (the game's window closes at once) or in the game's own window. |
| Message skip | Fast lets unvoiced dialogue be dismissed after a tenth of its usual wait; Classic keeps the game's. |
| Cloister of Trials | Ask offers to skip an unfinished Cloister of Trials when you enter it; Off never asks. |
| Story tutorials | Skip ends each story tutorial as it opens; Show plays it, with a Skip tutorial button. |
| Lightning dodge | The Thunder Plains lightning dodge keeps your game speed, or runs at 1× like the other mini-games. |
| Auto Tech Copy | **blank**: a note right under the row says what it presses |
| Skip intro · next launch | Skips the start-up logos and opening screens. The story's opening movie still plays. |
| Save anywhere | Off hides Quick save, Keep as a save and the quick save key, for a run without them. |
| Quick save slots | How many quick saves are kept; the oldest unpinned one gives way to a new one. |
| Text language · restart | The language of the game's text. Game default keeps its own setting. Takes effect after a restart. |
| Game folder | Choose another installed copy of the game. Only once the game has started. |

### Controls (header rows)

| Row | Description, or why blank |
| --- | --- |
| First person turns the leader | In First person view, the standing party leader turns to face where you look. |
| Click to move | Click or tap the floor to walk there; click a person, chest or save sphere to walk up and use it. |
| Menu repeat speed | How fast a held direction repeats in menus: Normal, Fast or Fastest. |

### Interface

| Row | Description, or why blank |
| --- | --- |
| Interface scale | The size of FFXU's menus, dialogue and HUD. The range depends on the window. |
| Auto-hide cursor | Hides the mouse pointer during play after 2.5 s without movement. Menus always show it. |
| Show FPS | A frame rate counter and a frame-time graph at the top left. The - key toggles it too. |
| Menu background | What shows behind the Esc menu: moving water glass, a plain blur, or a dimmed picture. |
| 3D spoils | The battle results show dropped weapons and armour as slowly turning 3D models. |
| Minimap: fog of war | Only inside Sin and the Omega Ruins: hides the parts of the map you haven't walked yet. |
| Minimap: room number | Shows the map's number and its area's short name beside the room map's place name. |
| Vanilla sphere grid bg | The Sphere Grid draws the original FFX's deep-space background instead of the field menu's. |
| Subtitle background | Draws a soft dark band behind subtitles and other lines that have no plate. |
| Subtitle speaker | The speaker's name before a subtitle: tinted, in a badge, or gold. Legacy keeps it inside the text. |
| Subtitle size | Subtitle text size, 50% to 200%, on top of Interface scale. Confirm returns to the default. |
| Autosave indicator | What appears at the bottom right while the game autosaves: a chocobo, text or nothing. |

### Mods (top rows)

| Row | Description, or why blank |
| --- | --- |
| Lua mods | Whether the Lua mods in FFXU's mods folder run. Off stops them all. |
| Mod actions | Opens the Esc menu's Mods page, which lists the actions the installed mods offer. |
| Allow cheat mods | Lets mods run game-changing actions (cheats). Off, every mod is refused them. |

## No line on purpose (not rows the shared helpers build)

| Rows | Why |
| --- | --- |
| Controls key bindings | A two-column table from `Binding()` and `ColumnButton()`; the brief names the Controls header rows only. |
| Mods cards and their inner settings (`PcMenuModCard`) | They carry their own text. |
| Mods footer rows: Reload all mods, Mods folder | Built by hand in `RebuildFooterRows` into `_modFooterHost`, outside the page stack, so `AttachDescription` cannot put a label under them. That would be a layout change, out of this lane. |
| The Developer page | Dev builds only. |

## Tests that failed first

- New `OptionsPanelDescriptionsTests` (4 tests), run on HEAD's `OptionsPanel.cs` plus only the `RowsForTest`
  accessor: 3 passed, 1 failed. `EverySettingsRowHasADescriptionOrIsOnTheAllowList` named rows from
  "Display › Resolution" on. The other three guard the new text (length, label equality, one label under its
  row), which HEAD did not break.
- Two existing tests were adapted: `SettingsChoiceGroupsTests.LongRowDescriptionWrapsCleanly…` and the fog-of-war
  lookup in `MapFogTests`. Not run before the change, so they have no fail-first result.
- Pass 1 did not compile (CS1061: `System.Linq` missing in `SettingsChoiceGroupsTests.cs`); fixed. In pass 2 the
  fail-first test stopped at its "at least 60 rows" count before naming any row; the assertions were reordered and
  everything run again. The results below are pass 3, on the committed tree.

## Checks (pass 3, on the committed tree)

| Command | Result |
| --- | --- |
| `tools/unity.sh check` | `FFXU compile ok`; 0 `error CS` lines (`check.log`) |
| `tools/unity.sh test EditMode "PcMenu\|Options\|SettingsChoiceGroups\|UserSettings\|QuitCodes\|SelfTestRetapGuard\|FloatSortGuard\|AllocationWindowsRuleTests\|UiOrderTests"` | 183 run: 183 passed, 0 failed, 0 inconclusive, 0 skipped; exit 0 |
| `tools/unity.sh test EditMode "<touch-filter.txt>"` (the 29 test classes that read the Settings pages) | 613 run: 612 passed, 0 failed, 0 inconclusive, 1 skipped; exit 0. Skipped: `SensorTests.KernelOverkillReadsTheMonsterRecordsStatOverkill` (`FFX_GAME_DIR not available in this test environment`). |
| Same touch filter, pass 2 (the same code; two assertions of one new test in the other order) | 613 run: 609 passed, 0 failed, 3 inconclusive, 1 skipped. `MapFogTests.RemasteredRevealDoesNotPopInstantlyWhileOldCellsStayShownAndRoomLoadSnaps`, `Spoils3DTests.ItemIconsCachesLookupsPerSessionAndRejectsNonItems` and `RealDataIsolationTests.TheRealDataFolderIsUnchangedByTheRun` refused because a live FFXU player had the real data folder open. Not this lane's code; the player had closed by pass 3. |
| `python3 -I tools/check-privacy.py` (after `git add`, before each commit) | `privacy: clean` |

## Not verified

- No player run and no picture, as the brief asks: the lines were not looked at on screen. Wrapping and row height
  are covered only by the B397 layout test, which still passes.
- The sentences describe the code; none was tried in play.

## For the reviewer and the next lane

- `OptionsPanel.RowsForTest(page)` (`internal`) lists a page's rows with a `RowKind`. A new setting row without a
  line fails the new test until it gets one, or a commented place in `Blank`.
- Display got lines too. The brief's list of pages leaves it out, but it says "every Settings row on every page".

## Left in `.scratch/`

`.scratch/settings-descriptions/`: `PROMPT.md` (the lead's), this report, `run.sh`, `variant.py` and
`touch-filter.txt` (the runner, to repeat the checks), `report2.py` and `measure.py` (tables and lengths), and the
cited logs `fail-first.log`, `check.log`, `test-brief.log`, `test-touch.log`. In `.scratch/`:
`unity-EditMode.GtidckAa.xml` (fail-first), `V5e4H6Yf.xml` (brief filter), `MnEWLz6m.xml` (touch filter),
`gq8JKiyI.xml` (pass 2's touch filter) and `unity-CompileAll.log.FTTIt8Vu`. No player, no data folder and no
process of this lane is left.
