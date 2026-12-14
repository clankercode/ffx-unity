# B362 blitz-sleep-marker: a sleeping blitzball player's minimap marker is drawn darkened

Owner report 2026-12-14 14:34 (build 173, `lchb08`, Stadium pool; text only:
`/data/projects/ffx-unity/.scratch/owner-2026-12-14-d/reports/2026-12-14_1434_lchb08/report.md`): "when a player is
sleeping in blitzball, they should have a darkened indicator on the minimap."

## What is known

- The minimap is FFXU's own blitzball radar: `Runtime/UI/Blitz/BlitzRadar.cs`, fed by `Runtime/UI/Blitz/BlitzState.cs`
  (decoded in place from the native snapshot, `native/ffx-unity-core/src/blitz.rs` + `src/abi/blitz.rs`; B154,
  B167, B175, B180 built it).
- Players can be put to sleep (and poisoned, and so on) by techs. Find where the game keeps each player's status
  in its blitzball player data, read-only. Use `upstream/ffx-rust`, the ff33 notes and `/data/projects/ffx-*` as
  references, read-only. Say in the report which field and bit it is and how you confirmed it.

## Do

1. The snapshot carries each player's sleep state (extend the ABI with a size test on both sides if it is not there
   yet; never write to the game's memory).
2. A sleeping player's radar marker is drawn darkened (the same marker, dimmed, still readable on both teams'
   colours, in both looks); it goes back to normal on waking. If the other blitz statuses (poison, others) are in
   the same field, list them; only sleep gets a look in this lane unless it is a one-line addition.
3. Fix the class: anywhere else FFXU draws a blitz player (cards, `BlitzCards.cs`), check whether sleep should show
   there too, and say what you did or left.
4. EditMode tests that fail first: the decode of the status field, a sleeping marker's colour, and waking restores
   it.
5. One live run on a developer save with a blitzball match (find one, or start a match through an existing
   self-test or launch flag) that logs each player's sleep state and marker colour as text when a sleep tech lands,
   or, if a sleep can't be produced live, a direct-state self-test that sets the decoded state and logs the
   marker.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux` (if native changed); `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Blitz"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-sleep-marker` (developer saves only).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-sleep-marker tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Not this lane

- Diagonal movement on the minimap (#301) and any change to the game's blitzball rules.
