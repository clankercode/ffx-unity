ready 7eeaf2540

# B583 bsyt06-fayth-model: the game's own; no code change

## How the room was reached
Developer save 657 (post-Yunalesca, `--loadpack`), then room warp `--view-jump=387,0`. The run held at event
`en/endg0200` frame 1087, at the owner's camera: eye (-0.87, 24.31, -10.91), target (-0.91, 5.00, -4.34), FOV 26.4.
Built from this lane's tree, run on x-left at 2000x1032 in both looks.

## Finding
The two tan wedges (x ~300 and ~1820) are tips of the fayth relief (room mesh 0) that show through the
`bsyt06-fp3` effect layer. That layer is texture 14848_19, flags 0x9: LessEqual, no depth write, no cull, One/OneMinusSrcAlpha. It is the
dark rock surface the game draws over the relief in this scene. Proof that the wedges come from the game's data and not from our port:
- Skipping fp3 (`--fx-skip=14848_19`) shows the whole relief, so fp3 is what covers it, and the wedges are the parts
  of the relief that stand in front of fp3's surface.
- With fp3 drawn exactly where the game puts it (`--fx-overlay-pull=off`), more of the relief shows through, in the
  same polygon shapes, **in both looks**. Our B552 overlay pull (drawn nearer the camera) hides most of it; the wedges
  are the remainder. With no depth test (`--fx-overlay-pull=always`), fp3 covers all of it.
- The wedge edges follow mesh edges, not depth-fight noise. The pixels are identical with actors hidden, and with
  morph, clear-gaps and under-floor turned off (`--no-morph --no-clear-gaps --no-under-floor`). Foliage is off in
  Classic, and Classic shows the same wedges.
- So the relief's own geometry sits in front of the game's fp3 rock surface at those points: game data. Our
  draw state for fp3 (test, write, blend, cull) matches the game's flags (EffectDrawView.cs Look from 0x9).

## Decisions
- No code change, as the brief says for a game-side cause. I did not push the overlay pull further to hide the
  rest: that would change every LessEqual overlay in every room (B552's tuned limits) to cover a game artefact.
  If the owner wants the wedges hidden anyway, a per-room fix would be needed; I left it out.
- No tests and no sweep: nothing in the drawing changed. Merged ffxu-dev, and both boxes are cleaned.

## Pictures (local, not committed; game frames)
- .scratch/bsyt06-fayth-model/run2/owner-remastered.png, owner-classic.png, game-*.png (repro, both looks)
- .scratch/bsyt06-fayth-model/iso/novfx/*, iso/nogen/*, iso/nofp3/*, iso/nofx/*, iso/pulloff/*, iso/pullalways/* (owner/game x remastered/classic)
- crops: .scratch/bsyt06-fayth-model/iso/crop-run2.png, crop-run2-classic.png, crop-iso-novfx.png, crop-iso-nogen.png, crop-nofp3.png,
  crop-nofx.png, crop-pulloff-remastered.png, crop-pulloff-classic.png, crop-pullalways-remastered.png,
  crop-pullalways-classic.png
- comparisons: .scratch/bsyt06-fayth-model/iso/grid-pull.png (pull off Rem/Cla vs fp3 skipped vs novfx Cla), iso/cmp-morph.png,
  iso/grid.png, iso/side.png
- geometry checks: .scratch/bsyt06-fayth-model/iso/edgesL*.png, iso/disc-facing.png, texdisc.png
