# B262 farplane-polish: B249's three look follow-ups

B249 `farplane-look` fixed the owner's Farplane reports:
- a pyrefly darting about inside Chappu;
- ghosts showing their inner geometry;
- far pyreflies too bright;
- Jyscal missing.

Its review left three follow-ups. See `/data/projects/ffx-unity/.scratch/landed/farplane-look/REVIEW.md`
(read-only), section "Follow-ups" and the pictures named there.

1. **Dark specks on faded silhouettes (follow-up 1).** The ghosts' half-res fade-depth pre-pass leaves a few dark
   specks along a faded actor's silhouette edges (`item2-r13-q69-ab.png`, right).
   - Find the cause: half-res depth sampled at full res across an edge.
   - Fix it for every faded actor, not only the ghosts. Candidates: a full-res depth, a 2×2 min when sampling, or a
     ZWrite depth pre-pass of the clone then ZTest LEqual. Pick the cheapest that removes the specks, and say why.
   - Cost: the pre-pass is +0.04 ms GPU today. Report the GPU and main ms before and after.
2. **Census the scattered-heads rule (follow-up 2).** `PyreflyCardTracker.MaxHeadSpreadOfWidth` (0.05 of the
   widest head) was measured only on ikai06's fp8, fp9 and fp10.
   - Run a census of keyed groups in the other pyrefly rooms you can reach on developer saves: Guadosalam
     (devsave 49 opens at `guad00`), Macalania and the Via Purifico if a developer save or a room warp reaches them,
     and ikai06 by room warp.
   - For each group, log its head spread over a few seconds of updates.
   - Confirm that no real fly's heads spread past 0.05. If some do, change the rule so they stay tracked while
     ikai06's scattered glints are still refused, and add a test.
3. **Far-fly hue (follow-up 3).** Far flies are slightly cooler than the game's: hue median 93 vs 60 at the 2330
   place. Brightness and size already match.
   - Find where the far colour comes from (`PyreSmokeMath.PlacedGlow` or nearby).
   - Match the game's hue at the same place in a Classic vs Remastered A/B, measured the same way as the review.
   - Keep near flies exactly as they are.

Item 4 of that list (a fix to an upstream ffx-rust doc) is not for this lane: upstream is read-only.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "PyreSmoke|PyreFarFly|PyreflyCard|ActorFader|Farplane"`
  (adjust the filter to the real test class names).
- Pictures, developer saves only:
  - before and after of a faded ghost's edge, cropped and zoomed;
  - far flies at ikai06 in Classic and Remastered.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/farplane-polish tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/farplane-polish/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- then each item's cause, fix, numbers and pictures;
- the census table (room, group, max spread);
- the tests (each failing without its fix);
- the cost and the sweep.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "frame time is
  work") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/farplane-polish`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves (B249 used an owner save; you
    may not; reach ikai06 by a room warp from a developer save).
  - `--exclusive` runs last at most 300 s and are windowed only.
  - Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/farplane-polish/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
