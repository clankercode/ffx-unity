land with follow-ups

Lane B602 mp-world-marks (API 62: map markers for players, pings and waypoints with heading, over_fog and ttl;
`ffxu.world.label`). Stepped-workflow review, agentType opus-5-6, with a visual reviewer. This file was written by the next
lead session from the review files; the verdicts are the reviewers'.

- Round 1 at a80a6a76a: fail, 2 majors (label flicker beside the HUD; a label made without a room) + 5 minors
  (review-1.txt), and visual findings (visual-1.txt). Fix plan fix-plan-1.md, fixes in fix-1.txt.
- Round 2 at 5d3a52199: code pass, 0 blockers, 0 majors, 5 minors (review-2.txt); visual pass, 0 blockers, 0 majors,
  7 minors, 1 of them older than the lane (visual-2.txt).
- Merged with ffxu-dev, mp-text-input and mp-place after round 2: ModHost.cs, ModManifest.cs and docs/modding.md keep every
  lane's block in API order, CurrentApi 65. Landing waits for the EditMode gate of this tree (gate-stack.log).

Follow-ups (BACKLOG):
(a) ModWorldLabels.cs NextAlpha: labels stand at full strength over the game's fade from black after a load. Scale by
    FoliageRuntime.ScreenFadeCoverAlpha; the same fault as mp-figures follow-up (b), so fix both together.
(b) ModHost.Api37.cs MarkerCoordinate: 1e39 passes the finite check on the double and is infinity as a float. Refuse it: a
    coordinate can come from a peer.
(c) docs/modding.md API 62: the room map names at most 24 things (MapView.MaxLabels); later labels are not drawn.
(d) Cost of 64 markers, 0.16 to 0.20 ms, cause not found: report MapView's Parts, bench moving marks, set
    UsageHints.DynamicTransform on label roots.
(e) Room map: ping ttl rings 3 to 4 times the dot, use the minimap's size; the Ping legend swatch lacks its dark outline.
(f) Eight peers round the leader read as one spiky shape: fade or push out those within an icon's width.
(g) Classic labels on bright sand have weak contrast: a stronger plate or a text outline.
(h) Not shown in a picture: the cutscene fade, the ping's fade-out, over_fog inside real fog.
(i) Older than the lane: the dev "No encounters" panel covers the room map's title.
