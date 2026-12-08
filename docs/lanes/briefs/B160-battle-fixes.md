# B160 battle-fixes: deaths, portraits, meshes and results the way the game shows them

Owner bug reports (2026-12-08, build 091 unless noted, Remastered unless noted), read-only copies with the owner's
picture, snapshot and save under `/data/projects/ffx-unity/.scratch/owner-2026-12-08/reports/`:
- `2026-12-08_1937_lchb02` (Luca, a battle): "pyreflies aren't spawned by machina I'm pretty sure. also something
  is going on with lulu's avatar on CTB bar".
- `2026-12-08_1947_cdsp02_2` (the Oblitzerator): "shouldn't have pyreflies for oblitzorator, and it faded after
  being killed which it shouldn't have done (the game probably has a flag for it, but it shows up in a cutscene
  immediately after)".
- `2026-12-08_1949_cdsp02` (results screen): "the equipment shown on battle results screen like flips faces between
  remastered and classic gfx".
- `2026-12-08_1823_klyt00_a` (build 090, Kilika woods battle): "Dinonix appears to have some bad animation frames or
  something because vertexes go a bit nuts on one of them. only for a frame or so at a time."
- `2026-12-08_1824_klyt00` (build 090): "fire moomba here has some like backface type issues, i noticed it once on
  loading a fiend model too (in encounter editor) but then when it loaded a 2nd time it was okay."
- `2026-12-08_1943_lchb04`: "it says ice moomba won, but it looks like a fire moomba? not sure if that's a bug with
  our code or not".

## Do (fix the class, not each report)

1. **Deaths follow the game's death kind.** FFXU's Remastered pyreflies (R1b/B79/B109 `PyreSmoke`, `PyreFlight`,
   `FxEvents` `Death` events: battle actor + kind, "2-5 the four fades, 7 shattering") and `ActorFader` must do what
   the game does for that monster: machina and other non-fiend deaths have no pyreflies; a monster the game keeps
   (a scripted or boss death that a cutscene uses next, like the Oblitzerator) neither fades nor gets pyreflies.
   Read the game's own death kind / monster flags (the battle actor's death type, the monster's data in the kernel or
   `mon` tables, the event that keeps it) rather than a list of names. Check Classic too (Classic must show exactly
   what the game draws).
2. **Lulu's CTB portrait** (lchb02): find what's wrong in the owner's picture (framing, model, outline B87, pose) and
   fix it for every member it can happen to.
3. **Meshes that spike or show back faces for a frame** (Dinonix; a moomba, once also in the encounter editor B134,
   fine on a second load): find the shared cause, e.g. a skinning/bone-count or weight issue on some frames, a
   first-load race (mesh used before its bones/bind poses are ready), a smooth-hands/`LoopSubdivider` or
   `NormalSmoother` pass on a monster, or culling/winding on a mirrored model. Fix it for all monsters; a census over
   the monster models (load each, pose a few motions, flag spikes and flipped winding) if it's cheap.
4. **Results-screen equipment flips faces between looks** (B107 drops-3d / B121 spoils-classic): the spoil model's
   faces or winding differ between Remastered and Classic; make both look right.
5. **"Ice moomba won" vs a fire moomba look** (lchb04: the blitzball-era Luca moomba race?): first check what the
   game itself says and shows (text vs model). If FFXU shows the wrong model or the wrong name, fix it; if the game
   does the same, say so in the report and change nothing.

## Saves

Copy the owner's saves you need into your run folder for `--loadpack=` (read-only originals; never write or commit
them; delete your copies when done): lchb02 `last-save/ffx_159`, cdsp02 `last-save/ffx_180`, klyt00 `ffx_102`,
lchb04 `ffx_174`. Developer saves and `--battle=` for the rest (e.g. devsave 52 `--battle=34,0,0`; the encounter
editor B134 for a given monster).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "PyreSmoke|ActorFader|Portrait|Spoils|Battle"` plus any
  new tests (death kind → effect rule, the mesh census if added).
- Live: before/after pictures or 60 fps clips per case under `.scratch/battle-fixes/` (never in git), both looks;
  `tools/xleft.sh sweep 7 15 27` exact; battle cost (main-thread work, render, GPU; mean, p95) before/after in one
  battle.

## When done

`.scratch/battle-fixes/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): each case's cause and fix (or
"the game does this too"), pictures, cost, files changed, tests, owner-check text.
