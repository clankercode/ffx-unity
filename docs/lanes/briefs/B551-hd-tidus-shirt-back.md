# B551 hd-tidus-shirt-back: the back of HD Tidus's shirt clips while walking

Owner report, build 176, Remastered, high-detail models on. Read only its text and `snapshot.txt`; never load or copy
the report's saves.

1. `.scratch/owner-2026-12-14-e/reports/2026-12-14_1722_bjyt12/` (Ruins · Fayth, `bjyt12`, ×2, camera Free):
   "some clipping at back of tidus's shirt here with high poly models (visible when walking around)".

The report was never given a lane (task #299). Builds since 176 landed B208 cloth-drape, B218 cloth-cull-root,
B438 costume-cloth and B469 wedding-dress-cloth, so first check whether it still happens on ffxu-dev.

## What is known

- High-detail field models: B158 hd-faces, B194 hd-sleeves (cloth on the HD party's sleeves, skirts and loose parts,
  incl. Tidus), B208 cloth-drape (drape and collision against the body), B225 hair-blend.
- Likely causes, in order: (a) a cloth piece on the shirt's back (or the hood/collar) without a body collider behind
  it, so it sinks into the back while walking; (b) cloth pinned weights wrong at the shirt hem, so the hem swings
  through the torso; (c) not cloth at all: the HD mesh's own skinning at the spine/shoulder blades on the walk clip
  (an HD bone weight the game's low-poly model doesn't need).

## Do

1. Reproduce first, live, on a developer save in a room where Tidus walks in the open (bjyt12 if a developer save
   reaches it, else any field room), HD models on, Remastered, ×1 and ×2: stills of his back mid-walk from behind
   and from the side at the frames where it clips. If it no longer happens, say so with those stills and stop.
2. Find which cause it is (the list above) by turning pieces off one at a time (cloth off, HD off) and comparing.
3. Fix the class, not the instance: if it's a missing collider or pin rule, fix it for every HD party member whose
   clothes have the same layout (Tidus, Wakka, Auron's coat back, Lulu's back belts), with a check over each.
4. Tests that fail first where the fix is code (collider/pin tables, per-character rules).

## Checks

- `tools/unity.sh check`; filtered EditMode (`Cloth|HdFaces|HdSleeves|ModelDetail|Hair|LookSwitch` plus the RULES
  guard words) with `tools/check-test-filter.py`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hd-tidus-shirt-back`, developer saves only. Before/after sheets of
  Tidus's back while walking (and of each other character the fix touches), from behind and from the side, at the
  same frames. Cost before/after (main thread, GPU, mean and p95) in one room with the full party.
- Sweep `7 15 27` if anything drawn by default changes.

## Pictures

The lead looks at your stills: put the before/after sheets in `.scratch/hd-tidus-shirt-back/` and name them in your
REPORT. Describe in words what each sheet shows; don't rely only on your own reading of them.

## When done

`.scratch/hd-tidus-shirt-back/REPORT.md`, first line `ready <sha>` or `blocked <sha>`.
