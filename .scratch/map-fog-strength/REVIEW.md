land with follow-ups

# B593 map-fog-strength: lead review (21c03f5e3 / b2dca9d29)

## Read
- Diff vs ffxu-dev: MapCommon.hlsl (MapFogVeil/VeilInk/VeilTone/CensusZone), MapSurface + MapSlab shaders,
  MapFog.cs C# twins, MapRenderer.FogStrength (redraw only on change), MapSettings.FogStrength + clamp +
  --minimap-fog-strength, MapView wiring, MapSelfTest.FogLegibility, MapFogTests (+237).
- Pictures: omeg00 room before/after2, omeg00 minimap after2, sins04 steep after2.

## Verdict
- The class is fixed with one rule: the veil keys only on fog visibility (gone by fogVis .5), its tone depends only
  on world xz, so it holds for every room and every angle. Explored ground, the frontier band and markers keep their
  rules; Classic has no veil branch.
- omeg00 before: every unwalked corridor, the round platform and the ledges read as lit teal shapes. After: a faint
  dark haze where the room is; the layout is gone, the explored path and frontier band stay bright. sins04 steep:
  the same. This answers the owner's "doesn't obscure much".
- The census measure fails today's look (silhouette 32-53 luma over the backdrop in all 4 rooms) and passes the
  veil (2.8-4.7). Light (0.5) still failed in all 4, so no Options row is the right call per the brief.
- GPU flat or lower in every phase. 72/71/0/1 touched EditMode, compile ok.

## Follow-ups (BACKLOG)
1. Main-thread "redrawn every frame" stress phases read +.26/+.25 ms mean after (n=2). Lane calls it noise, not
   proven; rerun with n>=5 if the map cost comes up again.
2. Unexplored ground may now be too hard to tell from "outside the room" for some players; owner check asks.
3. MapView reads UserSettings.Minimap.FogStrength every fog tick for a field with no UI row; harmless (O(1)), but
   the setting could be dropped to a const if no row ever comes.
