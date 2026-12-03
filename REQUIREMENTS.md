# FFX Unity -- Main Requirements

-  Must run at >100fps. 
- Must modernize graphics and provide a polished visual experience.
  - Includes updated models, textures, UI, shaders, lighting, environmental detials, level construction, puzzle polish, etc.
- Must compile to an easily distributed exe that uses the user's owned copy of FFX from Steam (they point it at their steamapps folder for FFX; which we should be able to autodetect in almost all cases).
- Must be at a level of completion and polish that it would be considered 'polished beta'. Not quite there for release but works as well as the release version will for 95% of people.
- Must support pluggable architecture allowing easy integraiton of plugin platforms like Fahrenheit
- Must skip logos on game start; must have a configurable option for skipping the intro sequence
- All cutscenes must be skippable
- Note: we can use the converted assets from the ffx-wasm efforts (message @exe-wasm-conversion-ffx-test agent via SendMessage to get info)
- Must support a rich debug/dev interface and tooling (going beyond what already exists), examples should include:
  - A fully 3d and navigable room graph, showing not just all locations (and at least some rooms) on the world map, but also allows zooming in to a local section of the room graph, warping to any of the rooms, seeing what is locked and unlocked, etc
  - 
- All FFX assets that the project uses must be extracted from the user's own game files (the unity ffx engine won't ship with them). 
  - When starting, an initialization routine finds whether extraction has been run and if it has not, then promopts the user to choose their FFX gamedir so it can extract any missing assets 
  - We should bundle any tools required for conversion, or download them on-demand (ideally via winget on windows; we can be way more flexible on wine)
  - Re-using FFX's assets does not imply that we will not be recreating assets or creating new assets; FFX's level geometry is quite oldd now, and many locations/rooms are not fully 3d and should be converted.
- Any non-3d environments converted to 3d
- Complete rebuild of the sphere grid UI and navigation system
- Full mouse (and tap) support
- Full Atel/Script/Story/Plot/Enemies/etc editor

## The goal for the primary agent.

/goal port FFX to Unity. Must run at >100fps. Must modernize graphics and provide a polished visual experience. Final product must be showcase ready and meet REQUIREMENTS.md.

## Notes

You can read anything under /data/project/ff33/ and /data/project/ffx-*/ folders.

You may install any required dependencies. You can use subagents, team mates, and workflows as you deep most appropriate in each case.

If there are any major unknowns you want feedback on, you can add a new section to REQUIREMENTS.md asking for them.

Also it would be great if you could give me status updates under ~/served-html/ffxu/. create an index.html page and create separate pages for each update. I like updates that showcase your progress and achievements.

## Open questions for Max

