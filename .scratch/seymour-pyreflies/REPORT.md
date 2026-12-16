ready 276260e42

# B447 seymour-pyreflies

## What changed and why
Seymour's Gagazet end is a cutscene: no effect event (B109/B428 never see it), only his actor alpha falls.
- `CutsceneDeaths`: one row per death (room, model, bursts, flies, spacing); its watcher sees the fade start outside battle and plays PyreSmoke bursts from the body's surface.
- `PyreSmoke.TriggerFromRig(holdBody)` keeps the first burst's body: the game hides it right after the fade starts (bursts 2-3 found 0 points before).
- `PoseSelfTest`: `--pose-walk` + `--pose-watch` walks first; encounters off for the walk; `--pose-clip-fade`.

C#, not Lua: it drives PyreSmoke's internal body sampler per frame without allocating, and the Lua API has no effect/pyrefly surface yet.

## Brief items
1. Done. Fade-driven and bound to the body. The row is mtgz02/m142: 3 bursts × 64 flies, 0.35 s apart, which is the whole 192-fly budget.
2. Classic is untouched: the watcher runs only while the pyreflies replacement is on. The cost is within budget (see below).
3. The test failed first: compile error CS0103 in `test-red.log`.

## Tests
`unity.sh check` ok; filtered EditMode (brief's filter + `CutsceneDeaths`) on 276260e42: 128/128, incl. 5 `CutsceneDeathsTests`.

## Live runs (x-left, developer save 91 only)
`--pose-walk=285,309 --pose-fight --battle-win --pose-watch-actor=m142 --pose-clip=360 --pose-clip-fade`: `mtgz02 m142 slot 8 fades (1.00 -> 0.97) at update 6475`, bursts 1-3 each from 253 body points; PASS.

## GPU cost (x-left, `--exclusive`)
B210's bench on devsave 7: `--fx-cost=3 --fx-cost-radius=30`, which is 192/192 flies.
- GPU **0.985 ms for 3 bursts = 0.33 ms per burst**, against the 0.5 ms gate.
- Its "NOT within" is the allocation check: +8.6 B/frame, inside the 164–234 B segment spread (noise).
- `GPU during the run: others 1.1% on average, 2.2% at most …; shader clock 800-800 MHz`.

## Stills (`.scratch/seymour-pyreflies/stills/`)
- `seymour-fade-60fps.mp4`: 360 frames at 60 fps, from the fade.
- `still-0010/0060/0120/0200/0300.png`
- `clip.csv`
- `gpu-cost.txt`
- `clip-run-gpu.txt`

## Follow-ups (rows worth adding)
- Seymour's earlier ends: Macalania (Seymour + Anima) and Bevelle/Via Purifico (Seymour Natus).
- Yunalesca in Zanarkand (znkd).
- Jyscal's sending.
- One row each, once a developer save gives the room and model.
