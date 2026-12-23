# B609 mp-place: ffxu.state.place: the game's place index (the save screens' number) and place_changed (API 65)

Owner request 2026-12-23: two-stage FFX multiplayer for FFXU. Stage 1 extends the Lua mod API and the native layer with what a multiplayer plugin needs and lands into ffxu-dev; stage 2 is the bundled multiplayer mod (OFF by default in every build) on the long-lived branch lane/mp-plugin, joining rooms on the existing ffx-multiplayer relay (Co-op and Fiend Master first, then every feature). This lane is STAGE 1, small: one read the chat plugin needs. Base ffxu-dev.
Why: the chat plugin picks the player's chat region from the game's place index (the number the save screens and
`ffxu.places.name(index)` (API 27) use), as the desktop mod does. FFXU already reads it: FfxGame.SavePlace
(unity/FFXUnity/Assets/FFXU/Interop/FfxGame.Map.cs:23, native ffxu_save_place in native/ffx-unity-core/src/abi/map.rs:48:
the forced place when the game sets one, else the save dictionary index; -1 before the game runs), and ModRuntime.MapName
(unity/FFXUnity/Assets/FFXU/Runtime/Modding/ModRuntime.cs:1207) reads it every 0.25 s to fill ffxu.state.map_name. Mods cannot read the number itself.
LANE mp-place (B609), API 65 (reserve it in the ModManifest.cs comment beside 56-64: "65 B609 mp-place").
Owned paths: unity/FFXUnity/Assets/FFXU/Runtime/Modding/ModHost.Api65.cs (new + .meta), your lines in ModManifest.cs (CurrentApi = 65 and the comment),
ModHost.cs, ModRuntime.cs and ModState.cs (one field), docs/modding.md (a `## API version 65` section after 64's place;
API 59 to 64 sections may not exist yet in your tree: put it after the newest one there, before the second `## Live
reload`), unity/FFXUnity/Assets/FFXU/Tests/EditMode/ModPlaceTests.cs (new + .meta). Keep out: native/ (the native read is enough as it is), the multiplayer
mod, every other lane's files.
Items, in order, one commit each, test-first:
1. `ffxu.state.place`: the place index as a number (1..1023), nil while there is none (before the game runs, -1 or 0
   from the game). Same reading moment as map_name (ModRuntime.MapName's 0.25 s step is fine; say if you move it), so
   `ffxu.places.name(ffxu.state.place)` and `ffxu.state.map_name` always agree. Only mods with api >= 65 see the key
   (StopApiNN pattern; lower api: the key stays absent). Tests: the state field with a fake SavePlace of 112, then 0
   (nil), then -1 (nil); an api 64 mod never sees it; map_name and place agree after a change.
2. Event `place_changed(place, old_place)` for api >= 65 mods: once per change, nil for none, never during a load's
   middle frames if map_name does not change then either (follow map_name's rule exactly and say what it is). Tests:
   one event per change, none on an equal read, order of arguments.
3. docs/modding.md API 65 section: the field, the event, the rule (forced place first, then the save index), that it
   reads what the save screens name, an example that prints `ffxu.places.name(ffxu.state.place)`. Say it is read only and
   needs no gate.
Tests: tools/unity.sh check; tools/unity.sh test EditMode "ModPlace|ModdingTests|ModStateTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"
(real class names only: check with tools/check-test-filter.py; drop any that do not exist and say so). No live run is
required; if a player run is cheap, one devsave run that logs the place through a test mod is welcome (x-left first).
Size: S. First edit within 10 tool calls; first commit within 30 minutes.
