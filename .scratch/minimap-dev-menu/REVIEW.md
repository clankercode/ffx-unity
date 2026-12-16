land with follow-ups
reviewed head f4918101b

# B466 minimap-dev-menu: lead review

Reviewer: the lead. The implementer (gpt-6.3-astra) inspected its own stills and clips; the lead read the native op,
the MapView changes and the stills.

## Findings
- **Safety (native ffxu_map_place):** runs only inside with_parked_boundary; refuses unless the room matches, B66's
  live gate passes (battle, menus, events, dialogue, pending jump) and control is on. place() trusts nothing from
  managed code: it checks the triangle index against the live table, maps every read, resolves switch kinds, refuses
  blocked kinds (1, 14, 48-63, 13 when flagged), requires the point inside the triangle and computes the height from
  the triangle itself. Writes only Ch_SetPos3 (POS, POS_NEXT, set flag), PNUM and the triangle word. No camera,
  follower or save writes. Native unit test covers the refusals and the writes.
- **Dev only:** BuildFlavor.IsDev gates the input, hint and self-test; FfxGame.PlaceOnMap checks IsDevBuild before the
  native call. A release player keeps ~ doing nothing in the room map.
- **Routing:** ~ / Y opens the Field Tools card only while the room map is Open; Esc/B/× close the card only; the
  card consumes input it handles so orbit keys don't also move the map. Bug report owns input (drag cleared).
- **Pictures:** room7-0130 (Beach 1080p): card on the left in the map's glass, switch on, mint ring and lifted
  arrow with X/Y/Z readout, faint origin arrow. room7-0223: coral ring over the sea, "No walkable floor", no drop.
  room52-0130 (Agency 720p): card docked right (opposite the arrow), drag over the floor. Matches the room map's look.
- **Cost:** closed map tools only check input/state; warm idle 0 B; open adds ~10-19 us to MapView.Tick.

## Checks (lane)
- Native clippy/build/install/test: core 880/0/2 ignored, importer 72/0, integrations pass.
- Unity compile + Linux build ok; EditMode (brief filter + MapDev) 336/0/3.
- x-left --selftest-minimap-dev PASS: devsave 52 Agency (interior, 1280x720), devsave 7 Beach (outdoor, 1920x1080),
  devsave 10 Promontory; resumed actor matched the accepted drop after a refused one; switch survived reopening.

## Follow-ups
- Physical pad, clipboard and camera/follower feel after a drop are not live-tested: owner check.
- Normal room triggers can fire on resume after a drop (by design; noted in the report).

## Owner check
Dev build, field: M to open the room map, then ~ (pad Y) for Field Tools. With the switch off, drag orbits and the
arrow can't be lifted. Turn on "Drag to teleport", drag the gold arrow (Shift/LB slows it), try open sea (red ring,
no drop), Esc/right-click cancels, drop on floor. ~ closes only the tools; close the map and walk on from the new
spot. Also try Place player with arrows/stick + Enter/A, and Copy position / Copy room ID.
