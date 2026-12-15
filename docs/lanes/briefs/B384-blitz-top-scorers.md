# B384 blitz-top-scorers: league / tournament top scorers, as a bundled Lua mod (on by default)

Owner idea (2026-12-15): "add to the blitzball intermission card the current tournament/league top scorers, and add a
small 'top scorers' window to bottom right of UI when playing blitzball (in tournament/league). Do this as a new lua
plugin (on by default)."

## What is known

- The game keeps blitzball league and tournament standings and per-player goal tallies in the save (the game's own
  "Top Scorers" / league tables in the blitz menus). FFXU's native blitz reader (`native/ffx-unity-core/src/blitz.rs`,
  FXBZ) reads the current match only (score, clock, holder, swimmers, team menus); nothing reads league/tournament
  scorer tallies yet. Find where the game keeps them (save storage, `bltz*` event scripts, ffx-rust read-only in
  `upstream/`), and which competition is running (league, tournament, cup, exhibition).
- Lua side: `ffxu.blitz.state()` (API 7, `ModHost.Api7.cs`, `docs/modding.md` §blitz) gives the match and the team
  menus (half-time and pre-match, room 347). The current mod API is 20 (B375). Bundled mods live in
  `unity/FFXUnity/Assets/StreamingAssets/mods/<id>/` (`mod.toml` with `enabled = true`, `main.lua`); copy the layout of
  `ronso-hint` or `boss-bars`. Mod windows/HUD: `ModWindows.cs`, `ModHudView`, the HUD avoidance (B349) so the window
  never covers the radar (B154/B175), the score/clock, the play menu or the tech card (B180).
- "Intermission card": the half-time set-up screen's card (B180 `BlitzCards`, room 347, `team_menus`). If the owner
  meant a different screen, say which you chose and why.

## Do

1. **Native + API:** read the running competition's top scorers (name, team, goals; at least the top 5, the player's
   own team marked) and the competition kind, read-only, offsets checked against ffx-rust. Expose them to Lua as a new
   API version (21): e.g. `ffxu.blitz.scorers()` returning `nil` outside league/tournament, else
   `{ competition = "league"|"tournament"|..., rows = { { name, team, goals, ours }, ... } }`. API ≤ 20 mods must not
   see it (isolation test). Update `docs/modding.md`.
2. **Mod `blitz-scorers`** (bundled, on by default, Settings › Mods turns it off; hot-reloads):
   - on the half-time card: a "Top scorers" section (top 5, the player's team highlighted);
   - in a league/tournament match: a small "Top scorers" window at the bottom right, top 3-5, compact, readable at
     16:9 / 21:9 / 4:3 and UI scales 1-2, never over the radar, score, menus or tech card; hidden in exhibition
     matches, the tutorial and outside blitz. Goals scored in this match count live if the game updates the tally live;
     say whether it does.
   - Both looks: Remastered styled like the other blitz cards; Classic in the game-window style other mods use.
3. If the Lua API needs growing beyond scorers (a window anchor, a card hook), grow it (RULES: Lua first, grow the API).
4. Tests that fail first: the reader on a known save buffer, the API isolation, the mod's layout rule (bottom-right
   box avoids the radar/score boxes at each aspect).

## Checks

- `tools/native.sh` clippy/build/test (native touched); `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Blitz|Modding|ModHud|HudAnimAvoidance|Scorer"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-top-scorers`, developer saves only (devsave 24 is the blitz
  recipe; make a league/tournament devsave with the dev tools if none exists and say how): pictures of the half-time
  card and the in-match window in both looks at 16:9 and 21:9, an exhibition match (window hidden), and the Mods page
  toggle. Look at every picture yourself and say what it shows.
- Cost: main-thread mean/p95 and allocations per frame in a match with the mod on vs off.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-top-scorers tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Not this lane

- Changing any blitz rules, stats or results; anything that writes to the game.

## Owner decisions

- 2026-12-15: the "intermission card" is the half-time card (as the lane built).
