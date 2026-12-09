ready 900f2241

# B197 field-pyreflies

## What and how
- Per-draw seam: `EffectDrawFilter` (EffectReplacements.cs:68); `CaptureDraws` :208; skip at EffectDrawView.Rendering.cs:400.
- `FieldPyreflies` takes each pyrefly card: one placed PyreSmoke fly per card, moved between the card's last two places (smooth ×1/×2/×4). It hides only that card's draws, so programs that mix pyreflies with other art keep the rest.
- Art by folder + sheet, never a bare name (FieldPyreflyArt.cs:55): shared `/dat_et/bat_eff/et_tex/` wisp + core, plus map sheets (genk01, znkd06, zkrn00/01, bvyt00).
- Classic, the Pyreflies switch and the opening (B79) are untouched.

## Review fixes (REVIEW.md, Opus high)
1. Core-only programs (bvyt05, genk06, maca04 glows) were hidden. A core now counts only in a program that drew a wisp this room (FieldPyreflies.cs:91, :105).
2. The census now counts core-only draws and fails if any is hidden.
3. A switch while paused rebuilds (EffectReplacements.cs:240, Kill).
4. The map-change kill no longer pops cards: `KillForLevel` (FieldPyreflies.cs:286, RemasterRuntime.cs:89), with respawn after the smoke's own kill (:224).
5. Cost: PyreSmoke builds no flies outside the view (PyreSmoke.cs:928, :1023).

## Checks
- `unity.sh check`: ok.
- EditMode `Pyre|IntroPyreflies|Effect|PyreSmoke`: 128 total, 124 passed, 0 failed, 4 skipped (gamma overlay). New: core-only, map-change kill, culling.
- Census (x-boss, 10 rooms): PASS, other draws hidden 0, core-only hidden 0, fly-card error 0. bvyt05 and genk06 now hide 0. Cards/flies: genk01 4/4, dome00 61/61, zkrn03 67/70, maca04 36/36, kino07 18/18.
- Clips (x-left ×1, 60 fps, both looks): genk01 + dome00, maca04, kino07, zkrn00, nagi05. PASS, 180 frames each.
- ×2/×4 PASS (run7/run8, before the review fixes).
- Sweep 7 15 27: 3/3 PASS, exact.

## Cost (maca04, densest, x-left exclusive, mean/p95 ms)
| | main work | render | GPU |
|---|---|---|---|
| Classic | 5.11/9.10 | 1.46/1.97 | 3.85/5.68 |
| Remastered (36 flies) | 6.18/10.46 | 1.62/2.13 | 4.55/5.73 |

Delta: main +1.06, render +0.16, GPU +0.69. Before the fixes main was +4.4: `smoke.build` went from 3.62 to 0.77 ms.

## Pictures (.scratch/field-pyreflies/)
- run13/fp13: `clip-<room>-remastered/` and `clip-<room>-pyreflies-classic/`.
- run11/fp11: `s*-<map>-{classic,remastered}.png` and census.tsv.
- run12/fp12/cost.txt.

## Owner check
"Remastered: in genk01's cutscene, Macalania (maca04), the Farplane entrance (dome00) and Zanarkand (zkrn00/03), the trailing pyreflies are FFXU's smooth flies, one per game fly, at ×1/×2/×4. Round glow motes stay the game's. Pyreflies Classic or the Classic look gives the game's back at once."

## Follow-ups
- Macalania motes, Farplane ribbons, aurora, Guadosalam orbs (left as the game's).
- Core-only map sheets (zkrn00 fp8–10) stay the game's.
- Review nits #5–#9: tracker pass-2 cost, double read per update, unkeyed draws, B79 head defaults.

## Lua first
Kept in C#: a per-draw hot path in EffectDrawView with zero GC per frame. Nothing new for mods to call.
