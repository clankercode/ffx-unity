# B573 walk-model-minigames: the chosen walking model falls back to Tidus in Sin's rooms and on a chocobo

Owner reports, builds 228 and 270, Remastered. Read only their text, screenshots, `map.png`, `snapshot.txt` and
`player-log-tail.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-20z/reports/2026-12-20_1643_sins04/` (Sin · City of Dying Dreams, build 270, ×2): "when
   using another character model for walking around, room transitions still change back to tidus."
2. `.scratch/owner-2026-12-20z/reports/2026-12-20_1644_sins05/` (Sin · The Nucleus, build 270, ×1, field, control
   on): "player model flickers between tidus and rikku here (I have rikku selected)". Screenshot: Rikku drawn,
   "Game speed ×1 for the mini-game" notice top right; the log tail has `ffx minigame: x1 for a challenge loop
   (state 0x00070007)`.
3. `.scratch/owner-2026-12-20z/reports/2026-12-17_1427_nagi00/` (Calm Lands, build 228): "if i set a player model
   for the overworld, it changes back to tidus when riding a chocobo." (Never triaged until now.)

## What is known

- Walk model history: B483 (mod), B514, B525 walk-model-keep, B534, B541 walk-model-save-sphere, B568 (BACKLOG has
  each entry and its follow-ups). B525 follow-up (a): "sins04 chest/platform beats unexercised live (no devsave at
  map 204)".
- `WalkModel.IsMinigame(state)` (`Runtime/WalkModel.cs` ~500): any native mini-game reason except 10 (the
  lightning dodge) drops the walker for the story's leader (`StateView3D.Walk.cs` ~52). B525 exempted reason 10
  because its loop runs in the background of the whole Thunder Plains room. Sin's rooms appear to run reason 7
  ("challenge loop") the same way while the player walks freely, so the walker drops whenever that state is up,
  and flickers if it toggles. A room transition that passes through such a state would look like item 1.
- Chocobo riding: the leader becomes the chocobo/rider model; decide what "the walker" means there (the chosen
  member riding, as the game draws Tidus riding) or whether riding keeps the game's model by design. The owner
  expects the chosen member.

## Do

1. Census every mini-game reason the native side reports (`MinigameSpeed.ReasonName`) against the rooms it fires in
   (developer saves; the room flags / atel view can show the state): which ones are real games the player plays
   with a non-field leader (Jecht Shot, blitzball, butterfly hunt, chocobo race...) and which are background loops
   during plain field walking (lightning dodge, Sin's challenge loop...). Fix the class: the walker stays whenever
   the player walks the field leader with control, whatever background loop runs; it gives way only when the game
   really swaps the leader's model or pose set. Prefer a rule from the leader's state (its model/pose set, the
   player flag) over a list of reason numbers; if a list is the only way, derive it from the census and test it.
2. Room transitions keep the walker (item 1): find why sins04's transition hands back (the B541 scene rule, the
   mini-game rule, or the room load) and fix it for every room.
3. Chocobo: the chosen member rides the chocobo (bones retargeted onto the rider seat as the game's Tidus is), or,
   if that cannot be done well in this lane, keep the walker for the dismounted parts and report the riding part as
   a follow-up with pictures. Say which and why in REPORT.md.
4. Tests that fail first: a background loop state with control keeps the walker; a real mini-game drops it; no
   flicker when the state toggles (hysteresis or a state-independent rule); a room change in Sin keeps it.

## Checks

`tools/unity.sh check`; `python3 -I tools/check-test-filter.py "<filter>"` then `tools/unity.sh test EditMode
"WalkModel|MinigameSpeed|StateView3D"` (adjust); the walk-model self-tests (`docs/dev-tools.md`); live pictures with
`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/walk-model-minigames`, developer saves only (find or make one in Sin, map
204/324, and one in the Calm Lands with a chocobo; `--warp`/room-warp if no devsave), Rikku and one HD member
selected; sweep `7 15 27`.

## Not this lane

The walker's look and physics (B534, B568, cloth lanes).
