land with follow-ups 1d00ba318

Review B437 npc-over-2d (lead review, 2026-12-17). Lane head 1d00ba318, one commit, 3 files (+132/-7).

## Findings
- No behaviour change. `MapLayers` gets two named helpers (`FarFirst`, `LayerQueue`) that are exactly the old inline
  sort and the old `baseQueue + i`; the call sites now use them. Same order, same queues.
- The three new tests pin the rule the lane found, not the instance: layers at view depth 10·z (the shader line is
  asserted), far-first order with id tie-break, layer queues after the opaque world and rebuilt room and before every
  blended effect; and the genk06 case from the game's own cameras (n057 at depth 284.85, the scene 0 backdrop at 2800,
  the scene 1 counter cut-out at 247.7 seen from scene 0).
- Pictures checked by the lead: `live/genk06-before-board.png` shows scene 0 with the counter painted into the far
  backdrop (the NPC in front) and the scene 1 close-up where the counter and pole are magenta-outlined cut-outs;
  `live/d48-remastered.png` shows the same room from developer save 48. Both match the report.
- Census (78 rebuilt rooms) is in `docs/rooms-3d-results.md`; option B would cover actors in 20 of 24 multi-scene rooms.

## Checks (lane's)
- compile ok; EditMode filter 173/175 (2 skipped); sweep 7 15 27: 3/3 exact.
- Land runs compile + the filter again after merging ffxu-dev.

## Follow-ups
1. Option B on an owner yes: invisible depth-only cut-outs from the room's other scenes, Remastered, 20 rooms.
2. Upstream `ViewProjection2` still untraced; 10·z comes from the shader.

## Owner check (to paste)
genk06 (Moonflow south wharf) stall: the NPC in yellow trousers stands in front of the painted counter, as in the
original game in this camera (the counter is painted into the far backdrop). Nothing changed; this is a yes/no on
option B: should Remastered hide actors behind painted counters using invisible cut-outs from the room's other camera?
