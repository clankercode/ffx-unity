You are the independent reviewer (and fixer) for lane B534 walk-model-physics-2 in
/data/projects/ffx-unity-wt/walk-model-physics-2 (branch lane/walk-model-physics-2, ready 9e883e0c0, report
edfc1ca7c). Work only in this worktree. Merge ffxu-dev first (it is 1 commit ahead), and keep both sides.

Read first: docs/lanes/RULES.md, the brief docs/lanes/briefs/B534-walk-model-physics-2.md, and
.scratch/walk-model-physics-2/REPORT.md. Diff: `git diff ffxu-dev...HEAD` (ClothFallback Foreign caps + final
Collide, ClothChains, ClothView, HairStrands, PartyHairRuntime, WalkModelSelfTest diagnostics, tests).

Lead's picture check (done; sheets in .scratch/walk-model-physics-2/sheets/): round 3 is accepted by eye. Sleeves
hang along the arms like real Yuna with no flap, and the skirt stays outside the legs. The whole-walk sleeve angle
(mean 15-21°, p95 48-55°) misses the brief's p95 ≤30° number. The skirt's p95 is also 40-93°, so the lead reads it as
the walk's swing. Don't tune for the number; do check that the sampler measures what it claims.

Review hard, then fix what you find (commit each fix, red test first where it is code):
1. `ClothFallback.Foreign`: which surfaces count as foreign (cross-character), and can it ever catch a character's
   own cloth? The native-cloth path and Classic must be untouched: prove it with a test or a byte-equal run.
   Kimahri's tail and the hair (brief items 1-2): are they covered, and do the report's numbers show it?
2. The final Collide per substep: cost, tunnelling with large steps (×2/×4 speeds, room changes, a load), and
   whether it fights the drape (B208) on real (non-walker) characters.
3. Allocation and per-frame work: the new diagnostics (hang angle, walk stats) must cost nothing when not asked for.
   No per-frame string or array allocs.
4. Tests: do the new ClothFallback/ClothChainRules tests fail on the old code? The two pre-existing garment test
   failures (c008, c005) only happen with the incomplete hd-sleeves census folder: confirm from logs/bisect-*.txt,
   and leave them as follow-ups.
5. Checks: tools/unity.sh check; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` starting from
   `Cloth|HairStrand|WalkModel|PartyHair|Costume|X2|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`
   (widen it if needed), then tools/unity.sh test EditMode with it. Write the final filter to
   .scratch/walk-model-physics-2/filter.txt. After any code fix: rerun the walk self-test, the sweep `7 15 27`, and
   one x-left side-view clip with FFXU_XLEFT_DIR=/data/shared/ffxu-runs/walk-model-physics-2. Use developer saves
   only. PIDs 2496191 and 1664712 are the owner's players; never touch them.

Rules:
- Never push, never run tools/wt.sh land, never edit the main tree.
- Run players only via tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs. Never end your
  turn to wait.
- Developer saves only; never open ~/.config/unity3d/.
- Nothing of the game goes in git: `git diff --name-only ffxu-dev...HEAD` must hold no picture, frame, clip or dump.
- Before each commit: restore any re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/; git add;
  python3 -I tools/check-privacy.py; commit. No attribution lines.
- Clean both boxes at the end.

Finish with .scratch/walk-model-physics-2/REVIEW.md:
- line 1 `land`, `land with follow-ups` or `do not land`;
- line 2 `reviewed head <sha>`;
- then findings, fixes (with commits), checks with numbers, an "Implementer quality (Opus)" section, follow-ups, an
  owner-check paragraph (Macalania mcfr02, walking model on with Yuna then Kimahri, ×0.5 and ×1: hair calm, sleeves
  hang and swing with the arms, skirt outside the legs, Kimahri's tail moves), and the paths of any new stills.
Commit it last with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head sha and the
filter you ran. Send that to "ffx-unity", then stop.
