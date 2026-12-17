land with follow-ups
reviewed head 834fc954a

B512 battle-entry-effect: independent review and fix of lane
748536946 (fix 2801984b4). The effect is faithful to the game's
opus_encount5 line decode, the C# side now bound-checks decoded
line floats, native no longer prints a blur trace every update in
production, and the full check set reran green on the fixed tree.

Findings

1. Faithfulness (verified against upstream ffx-rust, read-only):
   - entry.rs record offsets match opus_encount5_draw's p=recs+0x68
     relative fields (head/fade/texture vs screen positions at
     set+0x20-relative +0x30..+0x54, fade byte +0x2f). The (0,2048)
     offset from g_Ee_Gpr explains draw's ftol(start+offset) vs
     ftol(end) asymmetry; entry.rs and BattleEntry read the same
     split. Fade applies to the texture coordinate only
     (TexOuter pulls hi back by fade, TexInner by head) -- screen
     positions are raw start/end as in the game.
   - Alphas: fade byte x near/128 inner, x far/128 outer, matching
     the game's integer (fade_byte*near)/128. Radial colour
     (c9,c9,ca)/255, cb/128; signed line colour via Unit()
     (PS2 0x80 = 1.0). Depths read with saturating `as u32`, equal
     to ftol for the in-practice 0..128 range.
   - Kinds 1-3 only in practice: the chain hooks the ops 12/13
     callers themselves, so capture happens only when the game
     draws the swirl; --battle-entry=KIND forced writes are
     filtered to 0..3.
   - Bound checks (bug, fixed): native record count is capped by
     the fixed 0x740-line layout read from one preallocated block,
     but the C# Decode passed Sx/Sy/Ex/Ey/Head/FadeStep/FadeByte
     through raw -- NaN/infinite/absurd ends reached the mesh as
     enormous quads (the length check skips NaN length only).
     Fixed in BattleEntry.cs: non-usable end/start collapses the
     line to the middle; head/fade/steps out of range become 0.5.

2. Native hooks: chained Table.chain on OPU_ENCOUNT, EFFECT_ON,
   DRAW, BLUR_UPDATE always; RADIAL_LINE/RADIAL_BLUR only under
   trace; BATTLE_EXE only with --battle-entry. All main-thread
   guarded. No lock held across engine calls (next.call runs
   before PENDING/kept locks). Per-update allocation bounded:
   one Frame clone, ops capped at 64, the 0x2b800 record block
   read into a thread_local buffer. State: PENDING cleared each
   observe; Kept ring holds the last 4 updates and clears on
   update regression; blur kept 8 updates while the game updates
   it. --no-battle-entry is a C#-only gate (no pass added, no GPU
   work); native still captures -- one const call per update idle,
   same pattern as --no-battle-shatter. Acceptable, noted as a
   follow-up for symmetry.
   - Production spam (bug, fixed): observe() printed "ffxu entry
     trace: blur at update ..." unguarded, firing every update the
     blur is on. Now under trace_on() (let-chain form for clippy).

3. EntryPass stepping: StepsPerFrame(rate) splits multi-step
   frames with weight 1-(1-w)^share and zoom^share; rate < 1
   takes one scaled step -- correct at x2/x4 and x0.5 by
   construction, paused (0) holds. Live x2 probe PASS (375 frames
   drawn over 96 blur-on updates, trail followed). The lane's
   follow-up stands: through a load stall the trail keeps moving
   at the pre-stall pace while the lines hold -- cosmetic;
   defining stall semantics is out of scope here. RTs: Stop() on
   blur-off and Dispose release; Ensure reallocates on size or
   format change; trail half (Remastered) / quarter (Classic).
   MSAA/OpenGL: backbuffer guard skips the pass, parity with
   Shatter/Dream. Both looks drawn live.

4. Interaction: render order Dream +3, Shatter +4, Entry +6.
   Game state makes shatter (part 0) and entry (parts 1-3)
   mutually exclusive; if both flags are on, Entry composites
   over Shatter and seeds its trail from the shatter glass when
   fresh -- coherent. The lane's ShatterPass change is only the
   added `Glass` accessor; its look is unchanged (sweep exact).

5. Cost: zero when nothing is active -- pass disabled, no RT
   work, no mesh. While playing the lane measured GPU +0.264 ms
   Remastered / +0.232 ms Classic mean. Accepted.

6. Tests: BattleEntryTests pin the three rules (line from middle
   to ring end, fade on texture coordinates only, dark/lengthless
   lines take no quad). Reviewer added NonFiniteLinesTakeNoQuad
   (NaN/+inf/1e6/-1e6 ends give 0 quads and nothing non-finite to
   the mesh): red on the old Decode (run failed, 1 test Failed),
   green after. Native entry tests cover the encoding and the
   kept-blur/window rules; swirl() record reading has no native
   test (needs game memory; same pattern as other capture lanes).

Fixes (commits)

- a755121dd pin non-finite line handling in a red test
  (BattleEntryTests.NonFiniteLinesTakeNoQuad; red first).
- e4a80b9dd bound-check decoded line floats (BattleEntry.cs
  Usable/Bounded; a line's place must be finite and in [-2, 3]).
- 834fc954a guard the blur trace print by trace_on (entry.rs).

Checks (on the fixed tree, head 834fc954a)

- tools/native.sh clippy linux: exit 0.
- tools/native.sh test linux entry: exit 0 (entry::tests pass).
- tools/unity.sh check: exit 0.
- EditMode, filter `BattleEntryTests|ScreenPassesTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`:
  86/86 passed, 0 failed (.scratch/battle-entry-effect/review/editmode-final.xml;
  filter in .scratch/battle-entry-effect/filter.txt;
  check-test-filter ok, selects BattleEntryTests 19 tests).
- Live (devsave 7, --battle-entry=1, FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-entry-effect):
  x-boss hidden probe PASS both looks (Remastered 723 frames /
  101 blur-on updates 38..164; Classic 711 / 102, 39..166; blur
  time to 10.00); x2 Remastered PASS (375 frames / 96 blur-on,
  39..153). White stage (depths column 1 = Far per
  EntrySelfTest.Line, >= 0.94): 35 updates at x1 Remastered
  (99..133), 35 at x1 Classic (101..135), 35 at x2 (88..122);
  >= 0.5 for 65/65/64 updates -- the white stage is the same
  length in game updates at x2, wall time halved as the game
  intends.
- Sweep 7 15 27 on x-left: 3/3 PASS, 3 exact map/update matches,
  median/worst mean RGB difference 6.893 / 9.224.
- git diff --name-only ffxu-dev...HEAD: 22 files, no picture,
  frame or dump. Privacy check clean at every commit. Both
  boxes cleaned at the end (x-boss 522M, x-left 307M run folders
  emptied; traced evidence kept under review/).

Implementer quality (glm-5.4)

Done well:
- Faithful decode worked out from the game's own make/draw,
  including the (0,2048) offset asymmetry and fade-on-texture-
  only; the white-stage inset fix (2801984b4) was correctly
  diagnosed from the lead's sheets.
- Honest report: follow-ups named plainly (flat lines, HD blur
  shaders untranslated, trail-in-stall, x2/x4 pace unmeasured),
  cost measured rather than asserted.
- Red-first tests for the white-stage fix (reviewer's own red
  run reproduced the pattern for the bound check).

Done badly:
- The blur trace eprintln was unguarded in the production path.
- Decoded line floats were handed to the mesh unchecked.
- Advance-stepping at x2/x4 was argued from code, not measured
  live (coverage gap the lane disclosed, now partly closed by
  the x2 probe above).
- No native test for swirl() record reading.

Follow-ups

- Reproduce the game's radial line shader (lane: flat colours
  now) and translate the HD blur shaders instead of the
  over/under approximation, if the remaining look gap matters.
- Stall semantics: trail holds with the lines through load
  stalls instead of advancing at the pre-stall rate.
- x4 live pace (x2 now probed PASS; x0.5 argued from StepsPerFrame).
- Native capture under --no-battle-entry costs one const call
  per update; gate it like the C# side if symmetry matters.
- Native test for swirl() record offsets.

Owner check

Start a story battle (one of the underwater/placed-party kinds)
in both looks, at x1 and again at x2: the swirl should run from
the screen middle out to the edges, the whole screen goes white,
then the battle fades in through thin streaks. There must be no
inset white panel with a live border (the pre-fix artefact).

New pictures: none this review (lead's remastered sheets under
.scratch/battle-entry-effect/report/remastered/ stand; reviewer
ran probes and traces only, kept in review/trace-*.txt).
