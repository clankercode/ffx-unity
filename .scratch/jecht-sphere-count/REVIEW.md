land with follow-ups
reviewed head 1bdbba783

Lead review (small Lua lane; the MiniMax-M4 lane ran out of quota after its report, so no separate reviewer).

## Checked
- Brief Do 1-4: the count is always reachable (a folded field window, on by default, with a Settings › Mods row, plus an
  Esc › Mods action); a toast when a sphere is taken; reads only on room load, the 16-update watch and setting
  changes; header, mod.toml and docs/modding.md updated. "Which areas still have one" was not built: API 37 has no
  bit-to-room name (reported).
- The window and the menu line are asked for again only when their text changes; a closed window (setting off) resets
  `shown`, so turning the setting on reopens it.
- The picture `map-rem.png` was read: `> Jecht Spheres: 2/9` is folded at the bottom left, clear of the minimap, the
  encounter panel and the FPS line.
- Lane result lines: fail-first 3/9 (6 new tests failed), then 296/296; compile ok; live map PASS in both looks with
  0 exception lines.

## Follow-ups
1. If the player closes the window by hand (if the window offers a close), `shown` keeps its title, and the window
   stays away until the count changes or the room reloads.
2. A save loaded in a sphere room that holds exactly one more sphere than the last read is toasted (the report's own
   note).
3. Name the areas still to visit once the API gives a sphere's room name (B400 completionist can share this).

## Owner check
Load any save: the bottom-left title shows `Jecht Spheres: n/9` in every room; a click unfolds it; Settings › Mods ›
Jecht Spheres › Count window hides it. Esc › Mods shows the same count. Take a sphere: the toast `Jecht Sphere n/9`
appears and the title counts up.
