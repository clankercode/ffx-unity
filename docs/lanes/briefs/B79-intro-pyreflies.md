# Lane B79 `intro-pyreflies`: the opening's pyreflies where the game's are, one for one

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An agy lane, run as a workflow
(see "How to run it").

## Why (the owner, 2026-12-06)

"The intro sequence has pyreflies, like our custom pyreflies, and they are in the wrong spots, basically. So we want
like individual pyreflies where the vanilla pyreflies are and following a similar path. Right now our pyreflies work
okay for enemy deaths but that's the only case I've seen them besides the intro now. With the intro, our pyreflies
just like always appear in the same spot (and maybe even relative to the camera). We, however need them to be like
almost 1:1. They don't need to exactly replicate the vanilla pyreflies, but do need to be a suitable standin."

## What is there now

Lane B59 `intro-fire` (`Runtime/Look/Fire/OpeningPyreflies.cs`) replaces the opening campfire scene's pyrefly cards
(map 0x15d, `/map/znkd/znkd06/`, field programs `znkd06-fp5`, `-fp6`, `-fp17`, texture `14592_19_0_0_512_256`) in
Remastered. For each program it measures the bounding box of all that program's vertices in the effects capture
(`MeasureEmitter`), takes its centre, and every 3.4-4.6 s fires one whole death-style burst of `PyreSmoke` (12 flies
circling an upright axis, `PyreFlight`) there. So the flies always rise from the same three points, as a cluster,
on their own path, whatever the game's cards do. The game's own cards are hidden (the replacement skips them).

## What to build

1. **Find out what the game's cards do.** Per frame of the capture (`EffectDrawView.Frame`: `Draws`, `Positions`,
   `Colours`, `Uvs`; each draw's `First`/`Vertices`), for each of the three programs: how many cards (quads) there
   are, where each is (its centre), how big, how bright (vertex colour alpha), and how each moves over its life (start
   point, path, speed, spiral or not, when it appears and fades). Record a few seconds of the game's own cards
   (Classic, or `--pyreflies=classic`) as data (a scratch dump, never committed; nothing of the game in the repo) and
   as a 60 fps clip.
2. **One of ours per card, on its path.** Replace the cluster bursts: each live game card drives one of our glowing
   pyreflies at that card's position (smoothed between game updates as the rest of FFXU does, B27/B36), with our look
   (the PyreSmoke fly and its smoke trail), appearing when the card appears and fading when it fades. Matching cards
   from frame to frame needs a rule (nearest centre, the quad's slot in the draw, or its UV frame); pick one that
   holds through the game's re-ordering. A fly may wander a little round the card's path, but the path and the timing
   are the game's. If the camera moves or cuts, the flies stay where the cards are in the world, never fixed to the
   screen.
3. **Reuse, don't fork.** Add what PyreSmoke needs to draw a fly at a given point (a "placed fly" path beside the
   death burst's age-driven flight) without changing how fiend deaths look: the battle death pyreflies must be the
   same picture as today (prove it).
4. **Other pyrefly scenes.** The owner has only seen ours at fiend deaths and the intro. List the other field
   programs or battle effects that draw the same pyrefly texture (`14592_19_0_0_512_256`, or other pyrefly textures
   you find) across the game's rooms, and say which would get the same treatment cheaply. Don't build them in this
   lane; name them in the report.

## How to run it

Use agy's `run_workflow` (the built-in `run-workflow` skill): one workflow script that fans out the separable work
and keeps you, the lane's main agent, as the integrator. A sensible shape:
- **Explore (parallel):** one agent reads the capture of the game's cards (step 1) and writes the dump and a short
  analysis; one agent reads `OpeningPyreflies.cs`, `PyreSmoke.cs`, `PyreFlight.cs` and the shader and proposes the
  placed-fly API; one agent finds the other pyrefly scenes (step 4) from the effect tables and FFXU's effect ids.
- **Build:** you (or one agent with `workspace="inherit"`) write the code. Don't let two agents edit the same files.
- **Review (parallel):** one agent compares clips of ours against the game's cards frame by frame (positions and
  timing); one reviews the code and tests; one checks the death pyreflies are unchanged.
- Fix what the review finds, then rerun the checks.
Agents in a workflow don't see each other or this brief: put everything an agent needs in its prompt, including the
hard rules below. Each must finish with a short structured result.

## Checks

- `tools/unity.sh check`, `tools/unity.sh test` (0 failed; EditMode tests for the card-to-fly matching and the
  placed-fly path, on synthetic quads: no game bytes), `python3 -I tools/check-privacy.py`.
- The intro on x-left (`--selftest-intro-fire`, B59's self-test; extend it to check fly count and placement), 60 fps
  clips of the game's cards (Classic) and ours (Remastered) from the same start, side by side, into
  `.scratch/intro-pyreflies/clips/`. Done when each of ours sits on a game card's path and the counts match within a
  few.
- A fiend death in battle (save 7 `--battle=8,0,4`, B59's or R1b's self-test) looks the same as before.
- The sweep `tools/xleft.sh sweep 7 15 27` exact. Cost on x-left `--exclusive` in the intro: main-thread work, render
  thread and GPU, mean and p95, before and after.

## Files you own

`Runtime/Look/Fire/OpeningPyreflies.cs`, `Runtime/Look/Fire/IntroFireSelfTest.cs`, `Runtime/Effects/Remaster/PyreSmoke.cs`,
`PyreFlight.cs` and the PyreSmoke shader (additions only; the death burst unchanged), new files beside them, and their
tests. Read `Runtime/Effects/EffectDrawView*.cs` but don't change it: lane B76 `fx-capture-cost` is changing the
capture code now (if you need a change there, name it in the report).

Other lanes now: B76 fx-capture-cost (`Runtime/Effects/EffectDrawView*.cs`, `EffectBlend.cs`), B77 pose-cost
(`StateView3D.cs`), B78 il2cpp (build step), B11 viewport and B75 look-switch and C1 shadow-harness in review. Merge
`ffxu-dev` before you start and before you say ready.

## When done

Write `.scratch/intro-pyreflies/REPORT.md` in the worktree: what the game's cards do (count, paths, timing), how ours
follow them, the matching rule, the clips, the death-pyreflies proof, the other pyrefly scenes, the cost, the checks
with their numbers, and how the workflow ran (agents, what each did, how long). Commit on `lane/intro-pyreflies`
(REPORT.md with `git add -f`; `.scratch` is ignored).
