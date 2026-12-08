# B154 blitz-ui: blitzball you can play, drawn by FFXU

Owner (2026-12-08 20:1x): "please prioritize the blizball interface if you haven't already started it. It's blocking
my main playthrough." This lane comes first: the owner can't get past the story's blitzball match (Luca, Aurochs vs
Goers) in FFXU today.

## Why it's blocked (what the lead knows, to be confirmed first)

- A match is one Atel event script, `bltz0000` (story) / `bltz0002` (later matches), in room 62 (Luca Stadium,
  the pool), running on the field's script VM at 30 ticks a second. There is no blitzball engine in FFX.exe.
  ff33's static research: `/data/ff33-wt/notes/mp-blitz/findings.md` (read §1-§4 and §9; read-only, facts only).
- The match HUD (score/clock box, the player minimap with swimmers and marks, the HP bars, the action menu: Pass,
  Shoot, Dribble, Breakthrough, the target list, the "x-Man Breakthrough" banner, the shot/save mini-game) is drawn
  by the game in its own 2D layer and its message windows, plus the minimap (`graphicIsMiniMapInBlitzBall`
  `0x00641c70`, `MINIMAP_BOTTOM_BLITZBALL` `0x00b43dc4` in `upstream/ffx-rust/crates/ffx-prender/src/h3_glue12.rs`,
  `ffx-graphic/src/scene.rs`). FFXU draws its own windows (`Runtime/UI/MessageView.cs`) and only some of the game's
  2D layer (`Look/Fire/Ui2dOverlayPass.cs` draws `Pass::Ui2d`). Most likely: the blitzball HUD and its choice windows
  are missing or wrong in FFXU, so the player can't see or pick the plays. `CutsceneSkip.BlitzMatchMap = 62` already
  knows the room ("HUD windows read as open messages; never auto-confirm").
- Your first step is to find out exactly what's missing: play into the match and record what the game asks for and
  what FFXU shows (both looks).

## Getting to the match

No developer save starts at the match. Find the closest: devsave 30 is Luca with the Aurochs (B11's cutscene
pictures), 27 is the stadium (`lchb00`), 22 the harbour. Use `--map-jump`/the room warp (B66) or the game's own
story flow to reach room 62 with the match running. If none gets there reliably, build a self-test path that does
(walk the story with B98's message skip and B33's cutscene skip). Record the exact recipe in the report so the
owner's check and later lanes can use it. Never use an owner save unless the lead gives you a copy.

## Do

1. **Diagnose.** In room 62 with the match running: dump each update what the game shows (its message windows, menu
   slots, 2D draws, minimap state) and what FFXU draws. Name every piece that is missing, wrong or unclickable.
   Write it into the report's first section before building.
2. **Read the match state** natively, read-only, once per update while room 62 runs a `bltz*` event (nothing while
   not): score, clock and half, who holds the ball, the ten swimmers' and two keepers' positions, HP and team, the
   current choice window (which one, its rows, the cursor, the timer) and the shot/save mini-game. Use the game's own
   symbols and offsets (the findings note, upstream, `g_AtelEventEbpAddr64` `0x013270f8`, storage 6) with bounds
   guards like B151's `items.rs`. Wire record + C header + C# parser + ABI tests as RULES asks.
3. **Draw the blitzball HUD in FFXU**, both looks, 4:3 to 21:9: the score and clock, a clear minimap/radar (the
   pool from above with both teams, the ball, the holder, the marks), the holder's HP, and the play menu with every
   row the game offers (Pass / Shoot / Dribble / Breakthrough, the pass targets with their names and the game's own
   numbers), the timers. Keep it readable while swimmers move. It must not cover what the game draws in 3D that
   matters.
4. **Inputs**: keyboard and pad go to the game as they do now; the mouse can click a play or a target (walk the
   game's cursor with taps, then confirm: B117/B102's pattern; hover never acts; no double pick). Back as the game
   does. Movement (Manual A/B) stays the game's stick input.
5. **Play a whole match** with the self-test: first half, halftime, second half, the result screen and the return to
   the story (room 124). The game decides everything; FFXU only draws and sends inputs. B29 holds: FFXU never writes
   the match state, the score or the save.

Later, not this lane (note anything you learn for it in the report): "Rebuild blitzball to be fun and challenging"
(REQUIREMENTS), multiplayer blitzball (ffx-multiplayer owns it; don't touch its channels or seams).

## Checks

- EditMode: the match-state parser on fixed bytes, the HUD model, the click→taps planner.
  `tools/unity.sh check`; `tools/unity.sh test EditMode "Blitz|FieldMenu|MessageView"`.
- Native: `tools/native.sh clippy`, build, `install-unity`, test.
- Live: `--selftest-blitz` plays the story match to the end on x-boss hidden; pictures of each HUD state on x-left
  in both looks at 16:9, 4:3 and 21:9 under `.scratch/blitz-ui/`; `tools/xleft.sh sweep 7 15 27` stays exact.
  Cost while the match runs (main, render, GPU; mean and p95) and 0 outside it.
- Send the lead a short note as soon as step 1's diagnosis is known (the owner is waiting on it).

## When done

`.scratch/blitz-ui/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): the diagnosis, the match state and
where it's read, the HUD, inputs, the match recipe, cases checked, pictures, cost, files changed, tests, owner-check
text ("play the Luca match: ...").
