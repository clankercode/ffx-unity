# B369 gagazet-trial: flora on a dry path, and Wakka's ring-throw trial in `mtgz07`

Two owner reports, 2026-12-14 10:34 and 10:35, build 168, Remastered. Both are in Gagazet Submerged Passage (map 310,
`mtgz07`), the room of Wakka's trial. Read only the text and the screenshots:
`/data/projects/ffx-unity/.scratch/owner-2026-12-14-c/reports/2026-12-14_1034_mtgz07/` and `..._1035_mtgz07/`
(`report.md`, `screenshot.png`, `snapshot.txt`). Never load or copy their `quick-save/`.

1. **1034:** "there are underwater grasses and things drawn above water in the wakka-gagazet trial". The pictures show
   tall swaying kelp-like blades and corals over the path Tidus walks, from the camera's height down.
2. **1035:** "in the wakka gagazet trial, it seems like the animations were off for the inner layers, the ball would
   bounce at times that it wasn't clear that something was obstructing it."

## What is known

- FFXU adds its own plants: `Runtime/Look/Foliage/` (R6 wind/under-water sway, `FoliageRules.cs`, GPU grass), and
  `Runtime/Look/Flora/` (R9, `FloraMoss.cs`; B199 flora-rooms; B126 indoor tufts; B141 distance). A room's
  "underwater" choice and its plant kind come from those rules. The owner's grass may be FFXU's own under-water flora
  placed in a room that the game draws dry (or only partly under water), or placed at the wrong height.
- The trial is the game's per-frame challenge `mtgz0700` w22 (B170/B177 minigames-1x kept it at 1×; see
  `docs/dev-tools.md` and BACKLOG). Its rings are room parts animated by the game (room animations B19, smooth 3D
  B36, anim-drawn-moment B169, smooth-follow B146). "Inner layers' animation off" may mean FFXU draws the inner
  rings at a different moment or angle than the game's collision uses: the ball bounces on the game's rings, not the
  drawn ones.

## Do

1. Reach `mtgz07` from a developer save (`--devsave=N` plus Room Graph warp `--room-warp-list=310`, or a save near
   Gagazet). Take pictures in both looks at the owner's two camera spots (in `report.md`).
2. Bug 1034: find which FFXU system adds the grass (toggle Foliage/Flora in F12 or by flag) and why this room gets
   under-water plants above the water. Fix the class: the rule that decides wet/dry or plant kind per room or per
   surface, then a census of every room that gets under-water flora (list them, with a picture of each changed
   room), so no other dry room gets it. The game's own plants are not to change.
3. Bug 1035: compare the drawn ring layers with what the game moves and collides with. Record per frame for a few
   seconds the game's angle of each ring (or its part's transform) and FFXU's drawn angle, at ×1 and ×2. Say whether
   they differ (lag, a smoothing step, a wrong pivot, a skipped layer). If FFXU draws them wrong, fix it so drawn =
   game at each drawn frame; if they match, say so with numbers and say what else could make a bounce look unexplained
   (for example the Classic look shows the same).
4. Tests that fail first: the wet/dry rule for this room, and (if a drawing fix) the ring pose against the game's.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Foliage|Flora|RoomAnim|Smooth"` (adjust to what you touch).
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/gagazet-trial`, developer saves only: pictures before/after in both
  looks; look at them yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/gagazet-trial tools/xleft.sh --host x-left sweep 7 15 27` exact.
- Cost: say the flora cost in `mtgz07` before/after (main + GPU).

## Not this lane

- The trial's rules or difficulty; the game's own art; Baaj underwater look (#297).
