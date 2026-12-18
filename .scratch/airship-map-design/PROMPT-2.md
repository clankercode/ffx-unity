# B463b airship-map-design, round 2: our UI over the game's own 3D map (Opus, xhigh)

You take over lane B463b in `/data/projects/ffx-unity-wt/airship-map-design` (branch `lane/airship-map-design`). The
agent before you stopped after round 1. Start by reading, in this order:

1. `.scratch/airship-map-design/OWNER-PICK-1.md`: **the owner's new direction. It is the spec for this round.**
2. `.scratch/airship-map-design/PROMPT.md`: the rules of this lane. They all still hold: worktree only, xleft.sh
   players, developer saves only, no game files in git, the commit order, the Unity lock, memory, IL2CPP-safe code,
   frame time is work, and the REPORT format.
3. `docs/lanes/RULES.md` and the brief `docs/lanes/briefs/B463-airship-world-map.md`.
4. `.scratch/airship-map-design/REPORT-draft.md` and `STAGE1-READY.md`: what round 1 built (three diorama looks on
   their own relief, plus the label styles) and the seam asks in `seam.patch`.

## What changed

The owner looked at round 1 and changed the plan. Keep **the game's own 3D world map** as the game draws it: the
NavMap room's island, textures, colours, sea and clouds. **Replace every piece of the overlay** (the HELP bar, the
List/Input/Search buttons, the destination bar, the radar dial and the purple title strip) with our own UI. Base it on
the round-1 "instrument readout" labels, styled as FFX menu glass with Fahrenheit/Al Bhed brass accents. It must move
smoothly and respond to the mouse and to up/down/confirm/back on keyboard and pad, with one shared cursor.
OWNER-PICK-1.md has the details. Round 1's slate relief, contour lines, paper and vellum are dropped as the map
surface. Reuse whatever round-1 code still fits (tweens, label states, fonts, the readout brackets) and delete what
no longer has a use. Don't leave dead looks in the tree.

## Seam

B463a (landed in ffxu-dev at 42943e1e2) reads the game's map. You may only edit `Runtime/AirshipMap/` under `Look/`.
To show the game's own map under our UI you will likely need these changes (some are already in `seam.patch`):
- hide the game's overlay without hiding its 3D map;
- get each place's screen position from the game's own camera;
- read the game's current cursor and selection, and send it inputs.

Write each change as a small patch with a test in `.scratch/airship-map-design/seam-2.patch` and send the lead
("ffx-unity") one line: `seam ask: <what>, patch <path>`. The lead applies it or answers. Carry on with the parts that
don't need the change while you wait.

## Order

1. Merge `ffxu-dev` (the lane is 13 commits ahead and behind on today's lands). Fix conflicts in your own files only.
2. Find out how to draw the game's map without its overlay, from the game's own data and draw order. Take one still of
   the bare map from devsave 108 on x-left. Look at it yourself before you build on it.
3. Make 2-3 takes on the UI, as OWNER-PICK-1.md asks: for example FFX glass panels with brass trim, a Fahrenheit
   console strip, and a minimal readout. Use the same game-map view and the same four places in every take. Shoot idle
   and hover/selected at 1920×1080 and 2560×1440, plus one 60 fps clip each. Run `visual-review-and-fix` rounds until
   each take would pass an art director. Crop label edges at 1:1. Record each round in the REPORT.
4. Build a choice gallery (`choice-gallery` skill) at `~/served-html/ffxu/airship-map-2/`. Each shot needs a built-in
   per-shot flip/compare between the takes, with **the game's own screen and round 1's chart C as references inside
   that viewer** (owner rule, 12-18: galleries must compare). Run its server as a background job with a log. Add the
   gallery to `~/served-html/ffxu/galleries.html` under "Waiting for your picks", and move round 1's entry to
   Answered. Send the lead `stage2 ready http://x-boss:10435/ffxu/airship-map-2/index.html`. Don't open the owner's
   browser.
5. While you wait: measure cost (main + GPU, mean + p99, open screen at 1440p, about 1 ms GPU as a guide) and add
   input tests (mouse hover/click, wheel, up/down/confirm/back, mouse and keys sharing one cursor).
6. After the owner picks, the lead forwards the answer. Build the chosen take properly on the seam, polish it, then
   finish as PROMPT.md's "Finish" says (REPORT.md line 1 `ready <sha>`).

The owner's bar is high: it has to look like a shipped game's UI, not a debug overlay. Judge every still and clip
frame with your own eyes.

You may use one helper subagent for non-visual chores; no others. Never sit waiting: poll your runs yourself and keep
working in the same turn.
