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

## Further details

"Port" might be too strong a word. Recreate is maybe better, or reimplement.

Using gd-ffx and ffx-rust are useful for getting up to speed, but we do want to implement our own UI and state layers (using unity's ECS).
So we will need, eventually, C# libs that run the game state, the story/atel/battles/etc, C# libs for reading and writing saves, Unity versions of any models that we want to use directly, and then blender files and unity models for anything that we need to create or recreate.

Ongoing Goals:
- Upgrading the graphics, visual fidelity, flexibility, etc of FFX; the 'modernness' of the game's visual appearance should be incrementally updated and upgraded as we go. We wish to eventually be fully using a custom rendering stack for FFX.
- Remastering and remaking the UI, dialogue and cutscene mechanics, 

Eventual Goals:
- Rebuild blitzball to be fun and challenging.
- Appropriate seams for adding multiplayer components (eg blitzball vs friends, co-op play, and other multiplayer elements). Note that ffx-multiplayer is already working on all of this, and we should wait until it is stable before considering integrating with it. We don't want to develop a different incompatible system.
- Enhanced modding support for custom character models, modifying the NPCs, world, levels, item/enemy/npc/etc placements.

Possible Goals (also eventual; need to research/eval these first):
- New alternative to Atel: a new system for managing story/plot/progression/battles/etc. It should have similar seams for compatibility, but otherwise unconstrained. Part of this will require a two-way pipeline (for converting between the two). Our new system can support things that atel doesn't (those parts wouldd just generate warnings and get dropped from the 'to-atel' direction of that pipeline)

Long Term:
- FFX-2 support

## Open questions for Max

**Answered 2026-12-03.** The design records the decisions in section 2a
(`docs/superpowers/specs/2026-12-03-ffx-unity-design.md`); a reply to question 8 is below it.

1. **Target hardware for ">100 fps".** Default: 1920x1080, remastered "High" preset, a
   mid-range desktop GPU of 2021-2023 (RTX 3060 / RX 6600 class) and this machine's
   Radeon 8050S; budgets in the design, section 12. Is there a specific machine or resolution
   (1440p? 4K? Steam Deck?) it must hit?

Yeah that's a good start. I'd say we want to hit more like 160 fps on this machine using the current game's gfx, and 100 fps when we've built out the environments and upgraded models, lighting, effects, etc. 

2. **Platforms.** Default: Windows x64 first, Linux x64 second, no macOS. Steam Deck as Linux?

windows and linux as primary. macOS optional but whatever. 

3. **Build backend.** Unity cannot cross-build IL2CPP for Windows from Linux, so the default is
   Mono. If a Windows build machine is available later, IL2CPP gives some speed. OK as Mono?

Yeah i have windows machines available at that time. 

4. **Intro skip.** Logos are always skipped. Default for "skip the intro" (the opening movie
   and the first prologue movie): off, a setting in the launcher and options. Want it on?

In prod, default don't skip. For dev/now: default skip.

5. **Cutscene skip.** The game has no skip for scripted scenes; the default plays the scene at
   high speed behind a "Skipping..." card (story state stays exact), stopping at choices.
   Acceptable, or should skips jump straight to the end where that is safe?

We should aim to be able to skip anything near-instantly when we so choose.

6. **Texture upscaling.** Default: an optional AI upscale of the game's textures at import, on
   the player's machine, off unless chosen in settings (the upscaler downloaded on demand).
   Wanted on by default, or not at all?

On sounds good.

7. **Recreated characters and landmarks.** FFXU ships generic original art (terrain, foliage,
   water, skies, props, UI) and builds everything else from the player's files on their
   machine. Hand-made remakes of the game's own characters, monsters and landmarks would be
   derivative works, so the default is: none in the package; any made for the showcase stay
   local content packs. OK?

Yeah we can keep them out of the main package, but I still want it for me personally. How good can we get this game looking?

8. **Fahrenheit.** Its existing mods are 32-bit patches of `FFX.exe` and cannot run on the
   ffx-rust core. Default: a hook API with Fahrenheit's model (hook chains, call the original,
   game memory) that a Fahrenheit backend can bind to, plus ffx-rust's own .NET mods. Is a
   specific platform or mod the integration must run?

Are you suggesting that it would be possible to make fahhrenheit mods compatible? That does not really seem possible since we won't have any of the game's original exe bytecode, right?

We don't need to support Fahrenheit itself (not a goal).
We do want to support mods in general, though they don't need to be structured like Fahrenheit mods.
It would probably be most convenient if we could support lua mods or something like that which allows live reloading.

> Reply (agent): You're right, existing Fahrenheit mods can't run here: they patch `FFX.exe`'s
> machine code and read its memory by address, and FFXU has neither. What I meant was narrower:
> ffx-rust keeps the game's memory layout and function addresses, so a mod could hook "the
> function at this address" there in Fahrenheit's style. That goes away as the C# game replaces
> the core, so it isn't worth building. Plan now: Lua mods with live reload (MoonSharp: pure C#,
> MIT, works on Mono and IL2CPP) over a sandboxed API (state, events, requests, UI, content
> registration), plus content packs. Design section 11.0.


9. **Editors' order.** Default: Atel scripts (with live debugging), then enemies and
   formations, then kernel tables and text, then story/plot views. Different priorities?

- Atel scripts with live debugging: yes, and then the rest in that order sounds good. You can change the order if another order suits you better. Up to you.

10. **Distribution and name.** Default: a zip ("FFX Unity") with the program, no installer,
    and a first-run screen that finds the Steam install. Installer wanted? Another name?

That's a good start.

11. **Saves.** Default: FFXU keeps its own saves (sandboxed) with an "import my Steam saves"
    action that copies them in and never writes back. Should it use the game's save folder
    instead?

Own saves + import is good.

12. **Languages.** Default: text and voices follow the game's settings, English by default, the
    other languages the archive has selectable.

yep

13. **FFX-2.** Out of scope by default (the archive has it; the core does not run it).

After everything with FFX is done, then we can start on FFX-2 but not the priority right now.

14. **Publishing.** The repository stays local (no remote) until you say where it goes.

Yep that's all good. 
