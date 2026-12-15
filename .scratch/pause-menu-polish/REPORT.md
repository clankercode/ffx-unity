# B418 pause-menu-polish: report

## Commits
- `131dcb206`: all four items (native seams, C#, failing-first EditMode tests).
- `02346d2b5`: the live self-test `--selftest-pause-polish`. The "already at start screen" refusal now also covers the logo map.

## Items
1. **Triangle ×1.** MinigameSpeed reason 11: Triangle, config, shop, name-entry and save/load menus run at ×1. The player's speed returns 0.3 s after closing, with no notice. Results, sphere-grid board and blitzball keep speed.
2. **Quit to Start Screen**, between Keep playing and Quit to desktop: `ffxu_request_title` runs the game's own AtelJumpGameOver under LoadCover. Greyed with a reason during a save or load write, at the title or logo, and where the game refuses a load.
3. **Card title.** "Paused", or "Cutscene paused" only in an event. Confirm resumes.
4. **Fade.** Card, dim and glass follow the game's pause depth (`ffxu_pause_fade`, 16 updates).
5. **Tests.** PauseViewPolishTests (14) and MinigameSpeed cases failed first.

## Tests
- Native pause and saves tests pass.
- EditMode `PauseView|MinigameSpeed|SavesMenu`: 81/81 passed; the run is flagged because another player (not mine) wrote classic/chr files during it. Earlier wider filter: 206/206.

## Live (x-left, developer saves 7 and 22, run 20261216-015208, PASS)
- Triangle at ×3: ×3 before, ×1 while open, ×3 after closing.
- Fades (game time / wanted, largest step per frame):

| Scene | In | Out | Wanted | Largest step |
|---|---|---|---|---|
| Field ×1 | 0.506 s | 0.501 s | 0.500 | 0.063 |
| Field ×4 | 0.117 s | 0.118 s | 0.125 | 0.188 |
| Cutscene ×1 | 0.509 s | 0.500 s | 0.500 | 0.063 |

- No flash or pop; Enter resumed each time.
- Title reached from the field in 1.3 s, a battle in 10.7 s, a cutscene in 1.0 s.

## Stills and clips
All paths are under `/data/projects/ffx-unity-wt/pause-menu-polish/.scratch/pause-menu-polish/`.
- `run3/pause-polish-triangle-x1.png`
- Cards: `run3/pause-polish-card-{field-x1,field-x4,cutscene}.png`
- Quit page: `run3/pause-polish-quit-page-{field,battle,cutscene}.png`
- Start screen: `run3/pause-polish-title-from-{field,battle,cutscene}.png`
- Fade trace: `run3/pause-polish-fade.csv`
- 60 fps clips: `pause-fade-x1-60fps.mp4`, `pause-fade-x4-60fps.mp4`

## Follow-ups
- The Esc Home row still says "Quit to desktop"; renaming it ("Quit…") is the owner's call.
- The reset follows the game's start-up route (title, logo, opening), as a game over does.

## Lua-first note
The speed hold, title jump and fade need native seams and C# PauseView, so they stay C#. Card titles and Quit rows could be exposed to Lua mods later.
