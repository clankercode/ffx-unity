land with follow-ups
reviewed head 8e38b0e5f

Lead review (Opus slots full, GLM paused, agy out): code read in full for the native ABI
(`abi/jecht_spheres.rs`, header), `ModMapMarkers.cs`, `ModHost.Api37.cs`, the map hooks (`MapMarkers.LookOf`,
`MapView` legend/summary) and the bundled mod; pictures read: `u37-rem/minimap.png` (lavender star pinned on the
minimap rim, Moonflow - South Wharf) and `c37-rem/room.png` (dimmed star "Jecht Sphere 2/9" on the room map,
legend "Mod marker").

What holds:
- Native reads are bounds-checked (`is_mapped`), the room's script is read once per map on its own thread (-2 until
  then), `cap` is honoured, null `out` counts only.
- Markers are per mod (id-keyed), 16 a mod / 64 in all, cleared by `StopApi37` and `clear()`; the map's per-frame
  `Collect` walk allocates nothing; the registry detaches from `MapMarkers` when empty.
- Lua input is validated (room integer 0..65535, finite coordinates, icon/state names, size clamp, label clip 24).
- API gate `Api >= 37`, `CurrentApi = 37`, older tests moved to 36/37 fillers; docs section after 36.
- The mod is event-driven: update handlers only while a room's script is read or a sphere is still to take.

Follow-ups (not blocking):
1. `ModdingApi37Tests.cs` has 40 lines over 120 characters (tidy when next touched).
2. The label's count is overall (n/9); a per-region count was in the brief's ideas, not required.
3. B400 completionist can reuse `progress()`'s mask and the census table in `docs/modding.md`.
4. No developer save stands in a sphere room; the uncollected case needs `--map-jump=235,0`.
