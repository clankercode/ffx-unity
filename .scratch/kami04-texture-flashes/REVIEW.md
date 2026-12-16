land with follow-ups
reviewed head 46307a8a6

# B479 kami04-texture-flashes: review

Lane ready at cb5dd106c (report 096ae59ee). Review fixes: 898b457a6..46307a8a6, five commits.

## Findings

1. **Same rule as Build: yes.** `GrowthHold.WithholdUndrawn` matches `AppendPrimitives` and `BuildAtOneParts`:
   flags, UvSet per look, the ground |y| ≤ 0.1 exception, index bounds, degenerate triangles and line stride.
   New test `WithholdUndrawnWithholdsExactlyTheVerticesNoBuiltPrimitiveUses(atOne)` builds 300 random frames.
   For each frame it runs both rules and checks they agree, at ×1 and in the always-1x mix. It passes. Nothing was
   too loose or too strict.
2. **Real motion: one regression, fixed (deecc6671).** In the always-1x mix (`AppendBlend` / `AppendGpuPair`),
   suppose a drawn vertex is next to a withheld one. The withheld vertex has NeverBlend flags and a stale or zero
   position. The jump test measured the distance to that stale position, so the whole primitive was treated as a
   warp and did not blend (it popped). Now a NeverBlend target is not counted as a jump.
   Test `AlwaysAtOneDrawnVerticesStillBlendBesideAnUndrawnOne(quad)` failed first, with -10 where -5 was expected,
   in both cases. Live at ×2: no pops in the strips, and the sweep is within tolerance.
3. **Indices: safe.** Draws without indices are never built by `AppendPrimitives` / `BuildAtOneParts`, so they
   reuse nothing that is drawn, and skipping them is safe. Indices are read from the same capture as the
   vertices, so an index buffer that changes between captures uses that frame's indices.
4. **Allocation: 0 B a frame.** Test `WithholdUndrawnAllocatesNothingOnceWarm` covers it. Cost is in Checks.
5. **The census missed two-frame flashes: fixed (7d49ab2ad tests, a8cf2532d fix).** At 60 fps, one bad capture
   drawn without a blend stays on screen for two frames. Each of those frames equals one of its neighbours, so the
   "against both neighbours" rule saw 0 spikes. `Spikes` now also compares against the frames two away, so a
   held two-frame plateau counts. Fades, 30 Hz stairs and cuts that stay are still not counted.
   The test failed first with "Expected: 2 But was: 0". docs/dev-tools.md is updated (46307a8a6).
   With the new rule, the before run shows the bands clearly (3-11 spike frames, up to 191 luma). The after run
   shows only the entry-timing frames and lightning (see Checks).
6. **Flags.** `--fx-blend-unwritten` and `--selftest-room-entry` are in docs/dev-tools.md. They follow the
   self-test rules: the retap guard, a time limit and exit codes. Nit: a bad census directory exits 2, and the doc
   does not say so.
7. Minor: if a GPU read-back fails, the census keeps a zero row, and that row could count as a spike. It did not
   happen in these runs.
8. Minor: with no devsave, the census sits on the title screen until its 900 s limit. Then it reports
   "0 of 0 entries" without saying why. That happened on my first after run.
9. Before run: the walker got stuck in kami03 on walk rem ×1. That is the census walker, not effects.

## Fixes (each with a fail-first test)

- 898b457a6 review: tests for the withhold rule (both rules must agree; 0 B; NaN-safe held check)
- deecc6671 review: undrawn target is not a jump (always-1x pop beside a withheld vertex)
- 7d49ab2ad review: census spike metric tests
- a8cf2532d review: census counts two-frame flashes
- 46307a8a6 review: dev-tools spike rule

## Checks

- `tools/unity.sh check`: `FFXU compile ok`
- EditMode, the prompt's filter plus QuitCodes, on 46307a8a6: `testcasecount="172" result="Skipped:Ignored"
  total="172" passed="168" failed="0" inconclusive="0" skipped="4"`
- Build: `FFXU build linux64: Succeeded (0 errors)`. `Player synced to x-left:… (46307a8a6)`
- Live, x-left, developer saves 52 (jump into kami04, entrance 2) and 53 (walk in from kami03).

  Each spike cell is spike frames / max luma step:

  | entry | after (20261216-234903-140140) | before `--fx-blend-unwritten` (20261216-235251-419414) |
  |---|---|---|
  | jump rem ×1 | 0 | 3 / 183.2 |
  | jump rem ×2 | 3 / 120.5 | 9 / 190.9 |
  | jump cla ×1 | 4 / 81.6 | 7 / 171.2 |
  | jump cla ×2 | 4 / 49.8 | 11 / 181.0 |
  | walk rem ×1 | 1 / 21.7 | not reached (walker stuck in kami03) |
  | walk rem ×2 | 3 / 18.6 | 7 / 170.5 |
  | walk cla ×1 | 2 / 25.7 | 8 / 134.5 |
  | walk cla ×2 | 3 / 19.2 | 11 / 146.7 |

  After: `ffx room entry census: PASS (8 of 8 entr(ies) reached; …)`. Before: `FAIL (7 of 8 reached)`.

  What the pictures show:
  - Before: full-view green, violet and white bands, for example walk cla ×1 frames 106-108 and jump rem ×1
    frames 119-121.
  - After: no bands in any entry.
    - The jump spikes are frames 1-2: the room is drawn at full brightness with the door open, before black or
      the fade-in. That is follow-up 1. It now also shows at ×2 in Remastered.
    - The walk spikes are lightning and rain in the sky.
- Sweep `7 15 27`: `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median /
  worst mean RGB difference: 6.891 / 9.222 (0–255).`
- Cost: the Garuda battle bench (devsave 7, battle 8,0,4, Remastered, `--exclusive`), with about 1,100 effect
  vertices.
  - after: `ffx bench: PASS (283.7 fps, p99 5.61 ms; work 3.23/4.39/5.24 ms, render 0.89/1.20/1.45, gpu
    2.42/3.28/3.96; 326 draws, 4.8 KB GC a frame)`
  - before: `PASS (286.9 fps, p99 5.54 ms; work 3.20/4.29/5.20 …, 4.7 KB GC a frame)`
  - `probe/fx.blend-begin`, on update frames: mean 0.0119 → 0.0390 ms (+0.027), p99 0.0200 → 0.0564. Per frame:
    0.0012 → 0.0041 ms.
  - Main-thread work moved by less than the noise between runs, and GC is unchanged.

## Follow-ups

1. **Classic entry fade start** (report). A jump entry draws the room at full brightness for 2 frames before the
   fade-in. Review: this also happens at ×2 in Remastered. It belongs to entry and cover timing (LoadingScreen /
   WarpWait).
2. **Census "shown" in Classic** (report). Start the spike window after `cover` clears.
3. **Lightning** (report). Add a lightning-aware filter, or skip frames where every cell is brighter.
4. **Diagnostic line** (report). The `sp=… s=…` fields in `CensusDraws` stay.
5. Review: the census should fail fast, with a reason, when no field room is reached or the devsave is missing.
   It should not wait 900 s and then say "0 of 0".
6. Review: if a read-back fails, drop the frame instead of storing a zero row.
7. Review: the census walker got stuck once in kami03 (walk rem ×1, before run).
8. Review: docs/dev-tools.md should give the census's exit code for a bad directory (2).

## Owner check

Load a Thunder Plains save and enter Agency Front (kami04) from the plains (map 263, entrance 2). Use both looks at
×1.5, and once at ×1. The first second inside should show no full-screen green or violet bands; only the usual
mist and lightning. Do the same entering kami00-kami03: those rooms use the same kind of mist sheets and now take
the same rule. If you still see one bright frame on entering in Classic, say whether it looks like the whole room
flashing bright before it fades in (follow-up 1) or like coloured bands (this bug).
