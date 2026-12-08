# B149 room-shadows: shadow bugs in rebuilt 2D rooms (Thunder Plains kami01 first)

Owner (2026-12-08 17:2x, owner check 133, devsave 52 in `kami01`): "Okay, there are some shadow bugs, but otherwise
looks the same on load. This is in the thunderplains btw, is that right?" (Yes: `kami` rooms are the Thunder
Plains; `kami01` is the Travel Agency, a painted 2D room.) The owner hasn't said which shadows yet: find them. In
`docs/lanes/BACKLOG.md` ("Thunder Plains shadow bugs").

## What is known

- R13 `rooms-3d` (2c635894) rebuilds 78 painted rooms in Remastered: each painted layer is a plane projected from
  its scene's camera (`Runtime/Rooms3D/`, `ClassicProjectedLayer`, `FfxuRoomFloor`) and the walk mesh is a floor
  that takes real-time shadows (R7 `shadows`, B114 `char-shadows`) and SSAO (B124, now `DepthNormals` after B143).
  So 2D rooms got real-time shadows for the first time. Census: `docs/rooms-3d-census.md`. Review:
  `.scratch/landed/rooms-3d/REVIEW.md` (its `contact-look.jpg` shows kami01 floor shadows).
- B57 `blob-shadows` draws the game's blob shadows; B114 decides when real-time shadows replace them
  (`LayersOnly`, receivers). Open follow-ups in BACKLOG ("Shadows" entry): rooms whose floor is only screen-space
  cards (`swin04`, `slik04`, `hiku00`) have no 3D receiver and don't set `LayersOnly`; `ClassicSurface.hlsl:156`
  applies `FfxuMapShadow` without a `_ShadowReceive` gate; R13 says those three rooms "need a look in the next build".
- Likely suspects (check, don't assume): a character's shadow and its blob shadow both drawn (double shadow); shadows
  on the painted wall/counter planes where the painting already has shading, or cast through the counter onto the
  floor behind it; shadow acne or peter-panning on the near-flat floor; shadows cut at a layer edge or at the
  shadow distance; the light direction disagreeing with the painting's own light; party members behind the counter
  casting onto the front planes; SSAO halos around characters on planes.

## Do

1. **Find what's wrong.** On x-left, Remastered, devsave 52 (`kami01`: walk the room, the counter, the back door
   opening) and two or three more rebuilt rooms (one Luca, one Kilika 2D room, `znkd12`), plus `slik04`, `swin04`,
   `hiku00`: pictures with Shadows High, Low and Off, blob shadows on and off, SSAO on and off, and Classic. List each
   fault with a picture and its cause.
2. **Fix the class, not the instance** (RULES): one rule for every rebuilt room (e.g. which planes receive, how blob
   and real-time shadows hand over, depth bias for projected planes, light direction per room), with the three
   screen-space-floor rooms either fixed or falling back to blob shadows cleanly. Classic stays exact.
3. **Prove it.** Before/after pictures of each fault (under `.scratch/room-shadows/`, never in the repo); a census or
   self-test over all 78 rebuilt rooms that checks the rule (e.g. each room has exactly one shadow source per actor,
   no receiver plane above the floor gets a character's shadow, or whatever your rule is), PASS; cost (main thread
   work, render, GPU: mean, p95/p99) in `kami01` before/after; `tools/unity.sh check`,
   `tools/unity.sh test EditMode "Shadow|Rooms3D|BlobShadow"` (plus filters for code you touch); the sweep (7 15 27)
   stays exact; `--selftest-rooms-3d` still PASS. Write owner-check text in your report (the lead updates
   OWNER-CHECKS).

## When done

`.scratch/room-shadows/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): the faults found and their causes,
the rule, pictures before/after, census result, cost, files changed, tests run.
