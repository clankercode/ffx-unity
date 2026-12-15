# B397 fog-reveal: fog of war recedes with an animation; "Minimap: fog of war" with a description line

Owner request 2026-12-15 (in chat): "when the fog of war is receding on minimap, it should be animated instead of
instantly updating. also the settings for it should be like 'Minimap: fog of war' not just 'fog of war'. also for
this one i want a little description that says it only matters for inside sin and omega ruins (and any other map
where it is active but i think those are the only 2, not sure tho). in general i want a spot for a description for
each setting item, but we can fold that into a future task."

## What is known

- B371 map-fog (e2e8ac811; evidence `.scratch/landed/map-fog/`): native `ffxu_map_fog` copies the game's 64x64 fog
  bitmap only when its generation changes; `Runtime/Map/MapFog.cs` builds the masks (`BuildSmoothMask` 128x128
  Gaussian for Remastered, `BuildClassicMask` 64x64 point-filtered for Classic); `MapComposite.shader` applies them
  in the minimap, room map and Esc map. Today a new bitmap replaces the mask at once, so newly seen cells pop in.
- Only four maps keep fog (B371 audit of `rcbgGuideSetWalkFog`): 0x246 `sins02` (Sin, Sea of Sorrow), 0x248
  `sins04` (Sin, City of Dying Dreams), 0x24e `omeg00` and 0x24f `omeg01` (Omega Ruins). Check again that no other
  path sets the guide's fog, and name the rooms in the description from that.
- The setting row: `Runtime/UI/OptionsPanel.cs` ~l.530, Interface page, section "Map", row "Fog of war"
  (`_prefs.Minimap.FogOfWar`, `--minimap-fog`). Rows have no description line today.

## Do

1. **Animated reveal (Remastered):** when the bitmap gains cells, fade the newly revealed area in over about
   0.4-0.6 s (an eased blend from the old mask to the new one, or a per-texel reveal time), in the minimap, room map
   and Esc map alike. Several reveals in a row blend smoothly, without restarting. No per-frame allocation, no work in
   rooms without fog or after the fade ends. Game speed: tie the fade to real time, so ×2/×4 don't make it flash.
   Room loads, save loads and switching the setting on show the current state at once (no fade from black).
2. **Classic:** follow what the game does (check whether its own minimap animates the reveal); if it doesn't, keep
   Classic instant and say so.
3. **Label:** rename the row "Minimap: fog of war" (and say whether the Map section header still makes sense; keep
   the other map rows consistent, e.g. "Minimap: room number" if that reads better).
4. **A description line for setting rows (the mechanism, used here once):** add an optional one-line description
   to `ChoiceRow` (and the other row kinds that share it), drawn under the row in smaller, dimmer text, wrapped, that
   doesn't change the page's row layout when it scrolls or the selection moves. Use it on this row: "Only inside Sin
   and the Omega Ruins: hides the parts of the map you haven't walked yet." (wording from the audit). Filling in
   descriptions for every other row is a later task; just make the slot.
5. Tests that fail first: the mask blend over time (a newly set cell goes from hidden to shown over the fade, old
   cells stay shown, no fade on a room load), the row label, the description present and wrapping at UI scale 2.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Map|Minimap|Fog|PcSettings|Options"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/fog-reveal`, developer saves inside Sin or the Omega Ruins: a
  60 fps clip of the minimap while walking into unseen cells (before/after), both looks; a picture of Settings ›
  Interface with the new label and description at 16:9 and UI scale 2. Look at every picture and frame yourself.
- Cost in a fog room (main thread, GPU: mean + p95) and in a room without fog (must be unchanged). Sweep 7 15 27.

## Not this lane

- Descriptions for every other settings row (a later task); hiding markers in fog (B371 follow-up (b), owner's call).
