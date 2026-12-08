ready e15d2934
# B148 load-anywhere

## Route per state (native `ffxu_load_availability` → `LoadRoute`/`LoadWait`)
- 1 free control / title: load now.
- 7 cutscene, dialogue, movie, field menu: load now; the native load takes control like the developers'
  `TkDebugLoadViewerSave`. An open movie is skipped first; the game's menu is closed first (Cancel).
- 3 battle: `ffxu_request_battle_leave` ends it as an escape (END_FORCED=3, STATUS 1→2), releasing a
  scripted battle's camera; re-asked every 0.5 s while opening or a command is queued. Results close with
  Confirm; load fires after 0.3 s allowed; limit 30 s.
- 5 map jump / 6 title not ready: wait. 8 game's save screen: refused with reason; 2/0 "Not available yet".
- Same route: Saves Load, Load latest, title, F12.

## Prompt
"Load X? Leaves this cutscene|battle|movie|menu|scene; progress since your last save is lost." No quick
save promised where none can be made.

## Cover / fixes
`LoadCover` holds from the press until the loaded room is shown (B95 hold released); caps 35 s / 20 s;
refused loads drop it.
- Run 3: movie player left open → skip first. Run 4: Triangle menu held the jump → close first.
- Runs 6-13 (Garuda): opening taken as ending; end forced with a command queued; the tutorial's script
  camera held every end step; Cancel left the results open. All fixed.
- Run 14: leak check counted first-visit caches (+971 MB); baseline now load 1.

## Self-test (x-boss run 15: PASS)
Cutscene, Dialogue, Movie, Field menu, Battle, Map change: each loads (map, story, party right), then again;
longest black 0.00 s, no title frame. 10 loads: resident 2297→2278 MB, Unity 316 MB flat, no effects,
filters or music left.

## Owner check
Open Saves in a cutscene, movie, the Triangle menu and a battle; press Load: the prompt says what it
leaves, the loading screen covers it, the save loads. F12's developer save too.

## Files
native: abi/saves.rs, abi/saves/load.rs, battle.rs, game.rs, abi/core.rs, ffx_unity_core.h. C#: LoadRoute,
LoadCover (new), SaveController, SaveRules, MovieView, Ui, StateOverlay, LoadingScreen, LoadingView,
GameAudio, FfxGame.Saves, LoadAnywhereTest, SavesMenuTest; LoadAnywhereTests, SavesMenuTests;
docs/dev-tools.md. Lua: nothing (no load in the mod API).

## Tests
- native 346/0/2; clippy 0; `nm -D` has `ffxu_request_battle_leave`.
- `unity.sh check` ok; EditMode "Save|LoadHold|Anywhere" 161/159/0/2 skipped.
- Sweep 7 22 71: 3/3 exact (x-left, after merging ffxu-dev); saves-menu self-test PASS.
- RealDataIsolation failed: the owner's live game saved during the run; not this lane.
