land with follow-ups
reviewed head 2c6376865

# B426 menu-models-sharp review (Opus, high)

I merged ffxu-dev (4e9d65063, clean merge), reviewed `git diff ffxu-dev...HEAD` against the brief, looked at every before
and after picture by eye, and reran the live checks at the fixed head.

## Findings against the brief

1. **Cause of the soft models: fixed, and the fix holds.**
   - Cells now follow the drawn physical size: 1030x831 at 1440p with full-height lineups, 970x782 at 21:9.
   - UVs are exact and quads are snapped to pixels.
   - By eye, the 1:1 crops are clearly sharper: hair strands, buckles and the belt texture of Lulu's dress.
2. **Facing: fixed.**
   - There is no yaw search and no per-character offset.
   - Tidus faces the camera in slots 0 and 6 at 16:9 and 21:9, in both looks.
   - Side note, not a defect: the lane also slowed the focus turn (`focus * 0.45`) for every member.
3. **Weapons inside the frame: yes.**
   - Brotherhood stays inside the screen edge in every shot, through pull-back plus the off-axis shift.
   - In slot 6 it is drawn across Kimahri's figure, as in the owner's 0040 shot. It does not cross into his card.
4. **The `cardWidth * 1.75f` cap: not a sound rule. Fixed (979d3f58d, 4764a025f).**
   - It shrank every single-row lineup about 23% at 16:9, needed or not. Example: Yuna in slot 0 at 1440p, cell
     616 px high against 831 with no cap.
   - It was tuned by eye on Tidus-first shots (2.0 changed to 1.75 in the lane transcript). It knows nothing about the
     gear actually held, the slot or the outfit.
   - Now the lineup takes its height from the measured body+gear spans (`GearFitModelHeight`). A member may be pulled
     back up to 1.25x (`MaxLineupPullBack`) before the whole lineup shortens.
   - The fit is held at its lowest until the layout changes, so it cannot oscillate.
   - Test that failed first: `LineupHeightComesFromMeasuredGearNotAFixedCardAspect` (expected 618, was 453).
   - Result, model height in panel px (lane, then review):
     - 1440p 85%, Tidus last or no long gear at an edge: 535, then 693 (the full pre-lane height);
     - 1440p, Tidus first: 535, then 486;
     - 1080p, Tidus first: 457, then 421;
     - 21:9: 569, unchanged.
5. **Both looks: PASS in every run.** The classic shots (`09-16-*-classic.png`) were checked by eye.
6. **Aspect ratios and UI scales: PASS** at 1080p (UI 100%), 1440p (UI 85%) and 3440x1440, Tidus first and last.
   - `CellHeight` takes the physical size from `scaledPixelsPerPoint`.
   - The owner's 2643x1347 window at UI 85% is covered by `AtlasCellHeightMeetsOrExceedsDrawnSizeAt2394By1347`.
7. **Memory: down.**
   - Before: about 164 MB of picker targets (an 8-cell RGBA16F canvas with 4x MSAA and depth).
   - After: 22 MB at 1080p, 40-69 MB at 1440p, 64 MB at 21:9. The worst case at the 1600 px cap is about 267 MB, on
     4K screens only.

## Cost

- The lane's +0.37 ms main-work was mostly box noise:
  - its own picker work did not change (0.94 to 0.92 ms);
  - the shut-picker main-work rose too (3.40 to 3.57 ms);
  - box CPU was 27% against 20%.
- At the review head, measured the same way (Vulkan, exclusive, others under 1% of the GPU, CPU 19%):
  - open: 15.52 ms main-work, 6.41 ms render, 7.03 ms GPU, against 15.41, 6.39 and 6.96 before;
  - shut: 3.41 ms main-work, against 3.40 ms. Closed-picker cost is unchanged.
- What is real (about +0.1 ms main and GPU while open): each dirty cell now sets, clears and resolves its own MSAA
  canvas, seven times where it was once.
- The GL rerun was contended (others 10% of the GPU, box CPU 58%) and is not cited.

## Checks (at 4764a025f)

- `tools/unity.sh check`: compile ok.
- EditMode, brief filter plus guards: 220/220 (`review/test-fix2.xml`).
- Picker self-tests on x-boss: 1440p first and last, 1080p, 21:9, all PASS with 0 log errors (`review/f-*.log`).
- Cost: `review/f-cost-vulkan.log`.
- Sweep `7 15 27`: 3/3 PASS, exact (`review/f-sweep.log`).
- Privacy: clean.

## Follow-ups (not blocking)

- **Status-page strip:** it keeps the picker-sized atlas (up to 64 MB) for thumbnails about 90 px tall. Size the
  cells from the strip in `animateOnlyMarked` mode.
- **Per-cell resolve:** could batch the seven canvas set/clear/resolve passes (one multi-cell canvas region per pass)
  if the extra ~0.1 ms GPU matters.
- **Tidus first at 16:9:** the lineup is about 30% shorter than full height and Tidus is drawn at about 80% of the
  others.
  - To keep the lineup tall, the owner could allow larger pull-back, or let the blade cross the screen edge.
  - This is the owner's choice: try a build. Proposed for OWNER-CHECKS.
- The lane's `focus * 0.45` slows the focus turn for every member. It is harmless, but worth an owner look.

## Pictures for the lead (`.scratch/menu-models-sharp/`)

- `shots/review-1440p-last/01-hi-0-yuna-remastered.png` against `shots/after-final-1440p-last/01-...`: the lineup is
  back to full height when no long gear is at an edge.
- `shots/review-1440p-last/07-hi-6-tidus-remastered.png`: Tidus in slot 6 faces the camera, sword inside the screen.
  Compare `shots/before-1440p-last/07-...`.
- `shots/review-1440p-first/01-hi-0-tidus-remastered.png` and `shots/review-1080p-first/02-hi-1-wakka-remastered.png`:
  Tidus in slot 0 faces the camera, pulled back to about 80%, and the lineup is shorter. Check the size difference.
- `shots/review-21x9-first/01-*`: unchanged from the lane.
- `crops/before/1440p-first-tidus.png` against `crops/review/1440p-last-tidus.png`: sharpness at 1:1.
- `owner-crops/0051-tidus-1to1.png`: the owner's soft, turned Tidus, for reference.
