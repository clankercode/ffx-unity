# FFX Unity (FFXU): design

Date: 2026-12-03. Status: working design. The owner answered the open questions and added
"Further details" in `REQUIREMENTS.md` (2026-12-03 evening); section 2a records the decisions
and what they change. Where an older section disagrees with section 2a, section 2a wins.

## 1. What we are building

A Unity 6.3 LTS (URP) application that plays FINAL FANTASY X from the player's own Steam copy of
FINAL FANTASY X/X-2 HD Remaster, with modern graphics, full mouse and touch support, a rebuilt
sphere grid, skippable logos and cutscenes, a rich developer interface (a 3D room graph with
warping), editors for the game's scripts and data, and a plugin architecture. It ships as a small
Windows x64 program (and a Linux x64 one) with nothing of the game inside; everything of the game
is read or extracted from the player's install at first run.

Success, from `REQUIREMENTS.md`:

| # | Requirement | Measured by |
|---|---|---|
| R1 | more than 100 fps | the bench mode (section 12) on the reference scenes at 1920x1080 on the development machine (Radeon 8050S): **160 fps with the game's current graphics** (the classic path and early remastered), **100 fps with the upgraded environments, models, lighting and effects**; a mid-range desktop GPU (RTX 3060 / RX 6600 class) as the second target |
| R2 | modernised graphics, polished look | the remastered path (section 7) on every map; side-by-side pictures against the classic path and the reference oracle |
| R3 | easily distributed exe using the player's Steam copy, autodetected | the package (section 13); first run on a clean Windows user finds the game without help |
| R4 | "polished beta" | the sweep of all developer saves, the self-checks, the beta checklist (section 14) |
| R5 | pluggable architecture (mods; Fahrenheit itself is not a goal) | the mod API with live-reloaded Lua mods, content packs, a sample mod (section 11) |
| R6 | skip logos; option to skip the intro | settings + check (section 9); intro skip defaults on in development builds, off in release |
| R7 | every cutscene skippable, near-instantly | section 9 |
| R8 | rich debug/dev interface incl. a 3D navigable room graph with warp and lock state | section 10 |
| R9 | assets extracted from the player's files at first run; tools bundled or fetched | section 5 |
| R10 | non-3D rooms converted to 3D; old geometry recreated | sections 7.4, 7.5 |
| R11 | complete rebuild of the sphere grid UI and navigation | section 8.3 |
| R12 | full mouse and tap support | section 8.4 |
| R13 | full Atel/script/story/plot/enemies editor | section 10.4 |

## 2. Foundation: what exists and what we reuse

Three bodies of work exist next to this project (surveyed in `docs/research/`):

- **ffx-rust** (`upstream/ffx-rust`, MIT OR Apache-2.0): a Rust reimplementation of the Steam
  build's `FFX.exe`, function by function, that plays the game from the player's install without
  running `FFX.exe`. It has a platform seam (`ffx_host::platform::Platform`), a versioned
  game-state API (`ffx-state`, snapshots at every update), requests (developer saves, battles),
  effect-draw and cloth captures, a mod loader (file mods; .NET code mods), and readers and
  writers for every data format (VBF, Phyre, motions, scripts, kernel, text, sound).
- **gd-ffx** (`upstream/gd-ffx`, MIT OR Apache-2.0): a finished Godot 4 frontend for ffx-rust.
  Its GDExtension `ffx-gd` implements the platform with a null graphics device, runs the game on
  its own thread at 30 updates a second, and Godot draws the scene from snapshots: classic
  materials that reproduce the game's shader math, a remastered PBR path, native UI for every
  screen, the game's FMOD mix pulled into Godot's audio, a remake registry and mod packs, 2D rooms
  rebuilt in 3D, and an editor plugin. All 110 developer saves pass its sweep.
- **ffx-wasm** (UEWASM, AGPL; a static recompilation of `FFX.exe`): no general converted asset
  pack exists; only an offline media handoff (AV1/Opus) made from the game. Knowledge only: we
  take nothing of it, and nothing it converted (that would ship the game's content).

**Decision.** FFXU is a port of gd-ffx's architecture to Unity, on the same ffx-rust core:

- the game's logic, scripts, battles, saves and audio mix stay ffx-rust's (byte-exact behaviour,
  every story beat works);
- gd-ffx's GDExtension becomes a native library with a C ABI (`ffx_unity_core`);
- gd-ffx's C# views (about 43,000 lines) are ported to Unity views: same structure, same names
  where possible, Unity's APIs instead of Godot's;
- gd-ffx's importer (`ffx-import`) and binding generator (`ffx-state-cs`) are copied into
  `native/` and adapted.

Alternatives rejected: (a) re-implementing the game in C# from the data (years of work, and the
game's behaviour lives in 1.4M lines of ported functions and 17M script instructions); (b) running
`FFX.exe` and drawing over it (Fahrenheit-style; it cannot modernise the renderer or the UI, and
needs the 32-bit executable); (c) a Unity renderer over ffx-rust's draw stream (pixel-faithful
D3D11 replay; modern lighting and replacement assets are much harder than with a scene graph).

## 2a. The owner's decisions (2026-12-03) and what they change

**Recreate, not port.** "Port" is too strong: FFXU is a reimplementation. gd-ffx and ffx-rust get
us up to speed; FFXU's own layers replace them over time:

- **Our own UI and state layers, on Unity's ECS** (Entities). The views ported from gd-ffx are the
  first version, not the end state.
- **C# libraries that run the game**: the state, Atel scripts (events, story), battles, menus'
  logic, and save reading and writing. Then the game no longer needs ffx-rust's native core.
- **Unity versions of the models we use directly**, and Blender sources plus Unity models for
  what we create or recreate.

How we get there without breaking the game (the alternative (a) above, rejected as a first step,
becomes the destination, reached piece by piece):

1. **Now (M1-M4):** ffx-rust runs the game behind the C ABI; Unity draws it. This gives a playable
   game early and, above all, a **reference implementation running in the same process**.
2. **The C# libraries grow beside it** (`FFXU.Game.*`, plain C# on .NET Standard 2.1, no
   UnityEngine in the core logic so it is testable outside Unity): first the readers (archive,
   kernel tables, text, saves), then the Atel virtual machine, then subsystems. Each one runs
   **in shadow** against ffx-rust: same inputs, compare outputs every update (a state diff on the
   game-state API's fields), until it matches on the sweep of developer saves and recorded play.
3. **Switch subsystem by subsystem** when a shadow run matches; the native core keeps the parts
   not yet replaced. The ECS state is the C# state's home once it owns a subsystem.
4. **Atel#** (`ffx-atel-sharp`, MIT, Yutamago; in `/data/projects/ff33/references/`) already ports
   ffx-rust's VBF and script layers to C# with a byte-exact decompiler and compiler; it is the
   starting point for the C# Atel and archive layers (retargeted to .NET Standard 2.1 for Unity).

**Frame rate.** 160 fps on the development machine with the game's current graphics; 100 fps
once environments, models, lighting and effects are upgraded (R1).

**Platforms and builds.** Windows and Linux primary; macOS optional. IL2CPP release builds are
made on the owner's Windows machines when they are available; development stays Mono.

**Intro.** Logos always skipped; "skip the intro" defaults **on** in development builds and
**off** in release builds.

**Cutscenes skip near-instantly** (section 9 changes): the fast-forward-behind-a-card approach is a
fallback, not the goal. The goal is a skip that lands at the end of a scene at once: run the
scene's scripts to completion without presenting frames (no rendering, no audio, no waiting on
timers or fades: the core's speed control uncapped, plus jumping over waits the scripts make),
stopping at choices. The ff33 research on skips (`/data/projects/ff33/research/ffx/*skip*`,
`*cutscene*`, `*fmv*`) has the game's own skip paths and their pitfalls.

**Texture upscaling on by default** (section 7.6): an AI upscaler (Real-ESRGAN-ncnn-vulkan or
similar, MIT or BSD) downloaded on demand at first run, run on the player's machine; the
originals stay available.

**Recreated characters and landmarks.** Out of the main package, as planned, but wanted for the
owner's own build: the question "how good can this game look?" is a goal. Local content packs
(section 11.2) with remade characters, monsters, landmarks and environments, as far as quality
can go, for the showcase.

**Mods, not Fahrenheit.** Fahrenheit compatibility is not a goal (it cannot be: its mods patch
`FFX.exe`'s machine code, which FFXU does not have). Mods in general are: **Lua mods with live
reload** (MoonSharp or NLua under Mono; a sandboxed API over the game's state, events, requests,
UI and content registration), plus content packs. Section 11's .NET plugins and native hooks
become secondary.

**Editors' order** as proposed: Atel scripts with live debugging first, then enemies and
formations, kernel tables and text, story and plot.

**Distribution** as proposed (a zip, first-run game finder); **saves** as proposed (own saves,
import from Steam, never written back); **languages** as proposed; **FFX-2** after FFX is done;
**the repository** stays local.

**Later goals** (recorded, not scheduled): blitzball rebuilt to be fun and challenging;
multiplayer seams (blitzball against friends, co-op) that wait for `ffx-multiplayer` to be stable
and then integrate with it, not a second incompatible system; richer modding (custom character
models, NPCs, world, levels, placements of items, enemies and NPCs); possibly a new story and
battle system as an alternative to Atel, with a two-way converter (features Atel lacks warn and
drop on the way back to Atel), researched before it is planned.

Licences: ffx-rust and gd-ffx are MIT OR Apache-2.0; we keep their notices
(`THIRD-PARTY-NOTICES.md`). Unicorn (GPL, development-only) and Ruffle are never built in.
Fahrenheit (LGPL) and VBFExtract are references for facts only.

## 3. Architecture

```
Unity player process (Mono, x64)
 ├─ Unity main thread ─── FFXU.Runtime: GameHost → views (world, characters, effects, UI)
 │      │  P/Invoke (FFXU.Interop)          ▲ snapshots (held buffers, copied)
 │      ▼                                   │
 ├─ ffx_unity_core (Rust cdylib, C ABI) ── UnityPlatform (window/input/audio/null GPU)
 │      └─ game thread (64 MB stack) ── ffx-host executor: the game's own main, render,
 │         loader, FMOD and job threads (30 updates a second, real clock)
 ├─ Unity audio thread ── ffxu_audio_pull: the game's FMOD mix, 48 kHz stereo float
 └─ import workers (Rust) ── classic content → cache (.glb + metadata, textures, movies)
```

- **Threads.** The game runs on its own threads and never calls Unity. Unity's main thread calls
  the library (snapshots, requests, input, imports); only `ffxu_audio_pull` is called from the
  audio thread. Snapshots arrive at 30 a second; Unity renders at the display rate and
  interpolates between the newest two (one update behind, as gd-ffx).
- **Frame.** Each Unity frame: read the newest snapshot pair if the update number changed
  (decode once per update), compute the interpolation factor, pose the camera, the map's objects
  and the characters' bones, draw the effect geometry and the UI from the same snapshot, send
  the frame's input.
- **Spaces.** The game's render space (field x, y negated: right-handed, y up, camera along −z)
  is gd-ffx's (Godot's) space. Unity is left-handed: we mirror X. A point `(x, y, z)` in game
  render space is `(−x, y, z)` in Unity; a transform `M` becomes `S·M·S` with `S = diag(−1,1,1)`;
  the camera's rotation is `LookRotation(S·(−back), S·up)`. The classic import stays glTF
  (right-handed, y up, as gd-ffx writes it); Unity's glTF loader (glTFast) applies exactly this
  X mirror and fixes the winding when it loads. Everything that does not come through glTF
  (snapshots: camera, actors, bones, objects; effect geometry; cloth; walk meshes) goes through
  one helper, `FFXU.Gd.Space`; nothing else converts by hand.

## 4. Components

### 4.1 Native (`native/`, Cargo workspace, Rust toolchain pinned to ffx-rust's)

| Crate | What | Owner lane |
|---|---|---|
| `ffx-unity-core` (cdylib `ffx_unity_core`) | the C ABI: start/stop, platform, snapshots, requests (devsave, battle, map jump), input, audio pull, classic imports, textures, catalogues, effect draws, cloth, media events, Flash screens, names and text | native-core, native-import |
| `ffx-import` | the classic importer (copied from gd-ffx): maps, characters, 2D layers, textures, motions → `.glb` with `ffx_*` extras; catalogues; game data per map | native-import |
| `ffx-state-cs` | generates `FFXU.Api` (snapshot types and reader) from `ffx-state`'s schema | native-import |
| `ffxu-cli` (`ffxu`) | first-run import, `doctor`, `list`; run by the launcher or by hand | native-import |

The ABI's rules are at the top of `native/include/ffx_unity.h`: `ffxu_` prefix, an opaque
`ffxu_game*`, strings in a caller's buffer, binary results as held buffers valid until the next
call, JSON for structured results, `ffxu_abi_version()` checked by Unity at start (a mismatch
stops with a clear message).

### 4.2 Unity (`unity/FFXUnity/Assets/FFXU/`, one assembly each)

| Assembly | What |
|---|---|
| `FFXU.Api` | the generated snapshot types and reader (no Unity scene code) |
| `FFXU.Gd` | the Godot-style math the ported views use (`Transform3D`, `Basis`, `Aabb`), the space conversion |
| `FFXU.Interop` | P/Invoke declarations and the `FfxGame` wrapper (the C# face of the library; same method names as gd-ffx's `FfxGame.cs`) |
| `FFXU.Runtime` | `GameHost`, `GameStateView`, `StateView3D`, `ClassicLibrary`, materials, effects, cloth, 2D layers, audio player, movies, UI views, remaster and remake code, settings, launcher |
| `FFXU.Modding` | the plugin API (section 11): the only assembly plugins reference |
| `FFXU.DevTools` | the developer overlay, inspectors, room graph, editors' runtime side |
| `FFXU.Editor` | editor-only tools, build checks |
| tests | EditMode and PlayMode |

The porting guide (`docs/porting-godot-to-unity.md`) maps each Godot construct to its Unity
counterpart, so every lane ports the same way.

### 4.3 Folders at run time

| Folder | Holds | Default (Windows / Linux) |
|---|---|---|
| program | the player, `ffx_unity_core`, `ffxu`, notices | wherever unzipped |
| data | settings, the classic cache, logs, plugins, mods, the game's documents (saves) | `--data-dir`, `FFXU_DATA_DIR`, else Unity's `Application.persistentDataPath` (`%USERPROFILE%\AppData\LocalLow\ffx-unity\FFX Unity`, `~/.config/unity3d/ffx-unity/FFX Unity`) |
| game | the player's Steam install, read-only | detected (section 5) |

Saves: FFXU's own documents folder (open question 11; default: sandboxed, with an "import my
saves" action that copies the player's Steam saves in, never writing back).

**Two save books (the owner, 2026-12-03, lane B14).** "Save anywhere" saves are a convenience the
game never had, so they never mix with the game's own saves:
- **Classic book.** `documents/`: the game's `ffx_000` (autosave) to `ffx_199`, written only by
  the game's own rules (save spheres, map-entry autosave).
- **Anywhere book.** `anywhere/`: the same 0x6900-byte game files, plus an FFXU sidecar for each
  (the exact position, a thumbnail, a label).

A session started from an anywhere save stays in the anywhere book. The game's own save folder points there,
so its autosave and its sphere saves land there too. Loading a classic save returns to the classic book. The
classic book only ever holds saves made without a convenience load in their history.

## 5. First run and extraction (R3, R9)

1. **Find the game.** In order: `--game-dir`, `FFX_GAME_DIR`, the saved choice, then Steam:
   the Steam root (Windows: registry `HKCU\Software\Valve\Steam\SteamPath`, then
   `HKLM\SOFTWARE\WOW6432Node\Valve\Steam\InstallPath`; Linux: `~/.steam/steam`,
   `~/.local/share/Steam`, the Flatpak path), every library in `steamapps/libraryfolders.vdf`,
   and the app's manifest `appmanifest_359870.acf` (`installdir`). A folder is accepted when it
   has `FFX.exe` and `data/FFX_Data.vbf`. If nothing is found, a folder picker (mouse and
   touch) with the same check, saying which file is missing.
2. **Check it** (`ffxu doctor`): the archive opens, the executable's build is the one ffx-rust
   supports (the game core refuses others), free space for the cache.
3. **Import** what is needed before play, with a progress screen: the map and character
   catalogues, the text and fonts, the first maps; the rest imports in the background while
   playing (gd-ffx's model: requested ahead, cached, reused). "Import everything now" is an
   option (measured size and time are in `native/ffxu-cli/README.md`; measured 2026-12-03:
   9.7 GiB in 270 s at 4 jobs, of which 3D maps 6.0, character motions 1.9, 2D layers 1.15,
   characters 0.6). Import on demand is the default; "everything" leaves out the character
   motions (gd-ffx uses them only in its editor). Planned for Phase C: a shared texture store
   (each texture once, the source DXT kept as KTX2 instead of PNG embedded in every GLB), which
   removes the duplication (3.7 of the 5.2 GiB of unique texture data is repeated today).
4. **Remember** the folder and the cache's format version; a cache whose version differs is
   imported again, a missing file is imported when needed.

**The welcome** (the owner, 2026-12-03). A bare start never shows a placeholder scene. It shows a calm,
FFX-themed welcome made only of FFXU's own art: a dusk sea and drifting light. The welcome runs steps 1-3 with
plain-language guidance, offers a few first-run choices (language, import mode, importing the Steam saves), and
then continues **in the same process** into the game's opening. There is no restart. Every step that isn't
near-instant shows real progress. Returning players go straight to loading. Lane B8
(`docs/lanes/briefs/B8-first-run.md`).

Tools: everything the import needs is in `ffx_unity_core`/`ffxu` (Rust, no external converters).
Optional extras (an AI texture upscaler, section 7.6) are downloaded on demand into the data
folder, by `winget` on Windows when a package exists, else a pinned release download with a
checksum.

## 6. The game loop in Unity

- `GameHost` (a scene object, the only `MonoBehaviour` that owns the library) starts the game
  with the settings, owns the `FfxGame` handle, forwards focus and window size, and stops the
  game on quit. It is ported from gd-ffx's `GameHost.cs` (launcher hand-over, mod mounting,
  self-checks by command-line flag).
- `GameStateView` copies the held snapshot buffers once per update, decodes them
  (`FFXU.Api.StateReader`), and gives the views the pair and the interpolation factor.
- Input: Unity's Input System → DirectInput scan codes for the keyboard (`ffxu_scan_input`),
  mouse events (`ffxu_mouse_input`), XInput-shaped pad state (`ffxu_pad_state`); focus loss
  releases everything, as the original.
- Audio: an `AudioSource` with `OnAudioFilterRead` pulls the game's mix (48 kHz stereo); target
  queue about 100 ms, as gd-ffx. Replacement music and voices (remake content) mute the game's
  stream by id, as gd-ffx's R7a.
- Movies: the game's movies are WebM (VP8 + Vorbis) in the archive. The import extracts them
  into the cache and Unity's `VideoPlayer` plays them in step with the game's movie state
  (`movie_events`, `movie_state`). gd-ffx shows no classic movie picture; FFXU does.

## 7. Rendering

Two paths, switchable at run time (F7, as gd-ffx) and per map:

### 7.1 Classic (faithful; the validation path)

The game's materials as gd-ffx's `ClassicMaterials` reproduces them (Phyre's shader math, the
effect variants' render states: cull, depth, blend, alpha test, vertex colour, fog, UV scroll,
tone curve, glow), ported from Godot shading language to HLSL in URP (unlit, custom passes). The
game computes and blends in gamma: the classic path renders into a gamma-space intermediate
target (non-sRGB) and a final pass converts to the output, so blending matches the game; this is
gd-ffx's `ClassicPost` done the URP way. Checked against the reference oracle's pictures
(`docs/reference-oracle.md`).

**Classic stays the yardstick (the owner, 2026-12-03).** Match the reference now, before the
remaster's lighting, shadows and new effects make the picture drift on purpose:
- Classic is a permanent look, never removed. Every remaster feature sits behind the Look and
  Effects settings: lighting, shadows, post, effect replacements such as R1's pyreflies, and
  upscaled textures.
- The developer-save sweep always runs with everything set to Classic, and fails if any remaster
  feature is on, so drift in the remastered look can never hide a classic bug.
- **Gate:** a lane may land only if the sweep's pass count does not drop.
- **Target before remaster lighting (R2) starts:** at least 100 of 110 saves within 12/255. Each
  remaining one is explained as the reference's problem: a different moment, the reference's own
  approximation, or UI in the shot.

### 7.2 Remastered (default; R2)

URP Forward+ with physically based materials made from the classic ones (gd-ffx's remaster
recipes: de-lit albedo, derived normal, roughness and occlusion, per-material recipes and
overrides), real lights placed from each map's look data (gd-ffx's R-plan "look" per map: sun,
sky, ambient, fog, exposure), shadows, Adaptive Probe Volumes for indirect light (baked per map
from the rebuilt scenes at import time on the player's machine, or at authoring time for
recreated maps), screen-space ambient occlusion, reflection probes, a water shader (waves,
refraction, foam) for the shores and pools, volumetric light and fog (a custom pass), bloom,
tonemapping (neutral, with a per-map exposure), anti-aliasing (TAA or SMAA, setting), and
characters with skin, hair and cloth shading. Quality presets: Low, Medium, High, Ultra; the
budgets in section 12 hold at High.

### 7.3 Effects, cloth, screen effects

Effect geometry (FXDR from `ffx_host::vfx`) drawn with the game's blend states (both paths),
cloth from `ffx_host::cloth`, screen fades, filters and distortion as gd-ffx's
`EffectDrawView`/`ScreenEffects`. In the remastered path effects get HDR and bloom.

**Recreated effects** (the owner, 2026-12-03). Glitchy or dated effects are recreated as FFXU's own, rather than
repaired, so they can look their best and run smoothly at any frame rate. The first two are the pyreflies that
rise from fallen fiends and the footsteps in sand.

A registry maps a game effect (its stable id: map-scoped `level-fpN`, `magic-xxxx`, or a game event such as a
footstep or a death) to an FFXU replacement:
- a VFX Graph or GPU-particle prefab;
- its own anchoring: the effect's or actor's world matrix from the snapshot;
- its own timing: real time with the game's time scale, so it doesn't step at 30 Hz.

When a replacement is registered and enabled, the classic FXDR draws for that id are skipped. The game still
runs the effect's logic, sound and timing. Every replacement has a setting (Classic or Remastered effects, and
per effect where it matters). The classic draw stays the fallback.

The same registry is the seam Lua mods and content packs (section 11) use to add their own. Lane R1
(`docs/lanes/briefs/R1-fx-remaster.md`).

### 7.4 2D rooms in 3D (R10)

146 maps are painted 2D rooms (layered pictures over a walk mesh, fixed camera). gd-ffx's R7b
rebuilds a room in 3D from its layers: geometry from the walk mesh and the layers' depths,
planes projected from each layer, the painted light divided out. FFXU ports that rebuild and
goes further: every 2D room gets a 3D rebuild generated at import (on the player's machine, from
the player's files), and the rooms that matter most (the showcase list, section 14) get
authored dressing on top of the generated rebuild (generic original assets, section 7.5,
registered by the map's id). The original
fixed camera stays the gameplay camera unless a room's rebuild declares a free camera range.

### 7.5 Recreated assets

Replacement content is registered by the game's ids (maps, characters, effects, UI art;
gd-ffx's remake registry): a recreated map, character or prop takes over from the classic
import, everything else stays classic. What ships and what does not:

- **Ships with FFXU**: generic original assets that depict nothing of the game's own designs
  (terrain and rock materials, foliage, water, skies, clouds, generic props, particles, the UI's
  own art and fonts), shaders, lighting and look data, and the generators.
- **Made on the player's machine, never shipped**: everything derived from the game's files
  (the classic import, upgraded geometry and textures computed from it, the 2D-room rebuilds,
  room pictures).
- **Not shipped by default**: hand-made recreations of the game's distinctive designs
  (characters, landmarks, monsters). They are content packs (section 11.2) that load from the
  data folder; whether FFXU makes any for the showcase is open question 12 (default: only as
  local packs used for the showcase capture, not in the package).

### 7.6 Textures

Classic textures are imported at their native size, then upscaled on the player's machine by
default (section 2a): an AI upscaler (Real-ESRGAN-ncnn-vulkan class, permissive licence)
downloaded on demand at first run (checksum pinned), run in the background after the first maps
are ready, the results cached beside the originals; a setting turns it off and the classic path
can always show the originals. Never shipped: the upscaled textures are derived from the game.

## 8. UI and interaction

### 8.1 Native screens

Every game screen is drawn with UI Toolkit (runtime panels; gd-ffx builds its screens in code
as Control trees, which map onto `VisualElement` trees; custom drawing through
`generateVisualContent`): messages and choices, the field menu and every sub-screen, the battle HUD and command
menus, save and load, the PC menus, the Flash screens' replacements (opening, title, autosave
prompt), pause and options. The game's state stays authoritative: the screens draw the game's
values and cursor and send the game's inputs (gd-ffx G4). Text is decoded from the player's
archive (its languages and fonts); the UI's own fonts are original or open-licensed.

**The PC menu (Esc) is FFXU's own, not the game's** (the owner, 2026-12-03: the game's Iggy menu lags; recreate
it completely, with nothing of Iggy, and redesign it freely). Escape never reaches the game, so its
`g_FFEscMenu`/`escmenu.swf` never opens. FFXU's menu opens on the frame of the press, and the game holds at its
frame boundary while the menu is open. The settings are FFXU's, for this engine: display, graphics and
upscaling, audio, game, controls and interface. They're kept in one file and applied live where the engine
allows. Only what is truly the game's goes through the game: Change parameters (its `MsDebugFull*` functions,
as a frame-boundary request) and the boosters. Budget: no first-open spike, zero managed allocation per frame
while open, under 0.3 ms of UI main-thread time. Lane B7 (`docs/lanes/briefs/B7-pc-menu.md`).

### 8.2 Look

A consistent modern style (one theme: panels, type scale, colours, motion), 16:9 and wider,
scalable for 4K and for touch (larger targets), animated transitions that never delay the
game's input.

### 8.3 Sphere grid (R11)

A complete rebuild: the grid in 3D (nodes as lit spheres with their kind's glyph, links as
lights, the activated paths glowing per character), a camera that pans, zooms and orbits with
mouse, wheel, pads and touch (pinch, drag), a search and filter for node kinds, a path preview
(cost in moves and spheres), and actions (move, activate, use spheres) that drive the game's own
grid logic. The game's grid code stays the authority: actions go through the game (inputs or
ported menu functions called on the game thread through a request), never by writing results
into memory.

### 8.4 Mouse and touch (R12)

Every screen and menu clickable and tappable (hover states, scroll, drag). In the field:
click/tap to move (a path over the walk mesh, A* plus funnel over its triangles and links, fed
as stick input toward the next corner; any key or stick input cancels), click to talk or examine
the target under the cursor. In battle: commands, targets and turn order clickable. The camera's
free orbit (where the map allows) on right-drag or two-finger drag.

## 9. Skips (R6, R7)

- **Logos** at start are skipped always (the native opening's logo stage ends at once;
  Unity's splash screen is off).
- **The intro** (the opening movie and the Zanarkand prologue's first movie) is skipped by a
  setting: default **on** in development builds, **off** in release builds (section 2a).
- **Movies**: any movie can be skipped at once: the game's movie state is ended through the same
  path the game's own end of a movie takes.
- **In-engine cutscenes** (scripted events) skip **near-instantly** (section 2a). The game has no
  skip, so FFXU makes one that keeps the story state exact by running the scene, not jumping it:
  the core runs the scene's updates without presenting them (no frames drawn, audio muted, the
  speed control uncapped, message boxes and timed waits completed at once, fades ended), until the
  player has control again (the snapshot's control state); a choice inside the scene stops the
  skip and is shown. Target: a typical scene in well under a second. Where running is too slow (a
  long scene), the skip jumps over waits the scene's scripts make (the Atel VM's wait opcodes),
  which the C# Atel (C2) makes direct. The ff33 skip research lists the game's own skip paths
  and their crash pitfalls (FMV force-skip, Yunalesca's scene, aeon intros, battle intros).
  Fallback while the fast path is built: the same run at the core's top speed behind a
  "Skipping..." card.

## 10. Developer interface (R8, R13)

Shown with F12 (and a three-finger tap), off in release builds unless enabled in settings.

Function keys (gd-ffx's): F1-F4 are the game's own boosters (Turbo, Supercharge, encounters,
the fourth) and always reach the game; F9 the FPS and frame-time view; F10 the options; F12 the
developer overlay. FFXU never binds F1-F4 to its own tools.

### 10.1 Overlay and inspectors

FPS and frame-time graph (F9), the game's state (map, entrance, story progress, battle,
control), actors (models, positions, motions), the snapshot inspector (every field of the
game-state API, live), effects and their owners, audio events, a free camera, time controls
(pause, step one update, speed), the render path and debug views (albedo, normals, lighting,
overdraw), the requests (developer saves, battles by formation).

### 10.2 The room graph (3D, navigable)

- **Data**: the map catalogue (every map, its area, 2D or 3D), the exits of each map (target
  map and entrance), the encounter maps, the world map's places (an authored layout of the
  areas over a stylised Spira map: original art), each room's picture (captured from FFXU's own
  render of the room at import, never shipped).
- **View**: Spira in 3D with the areas placed on it; zoom into an area to see its rooms as 3D
  nodes (a force-directed layout of the exits graph, seeded by the areas' geography) linked by
  their exits; zoom into a room to see its picture, its exits, its encounters, its
  developer saves.
- **State**: visited (from the save's data), the current room highlighted, locked and unlocked
  exits: each exit's condition as found in the room's event script (the trigger's story
  progress check, read by a script-analysis pass over `ffx-script`), evaluated against the live
  story progress. Exits whose condition the analysis cannot read are shown "unknown", not
  guessed.
- **Warp**: to any room and entrance (`ffxu_request_map_jump`), or to the nearest developer
  save; a warning when the story state does not fit the room.

### 10.3 Command console

A console (backquote) with the requests and debug commands, scriptable for tests.

### 10.4 Editors (R13)

In-game and Unity-editor windows over ffx-rust's data crates, exported through the library:

- **Atel scripts**: per map and per battle: workers, entry points, disassembly with names
  (natives, variables, messages), edit and assemble (byte-exact round trip), find usages,
  a control-flow view, and live debugging (the running workers, their current entry and
  instruction, breakpoints on story progress changes).
- **Story and plot**: the story progress values in order with the scenes that set them (from
  the script analysis), jump to a point (with the warp), flags.
- **Enemies**: monster stats, AI scripts, drops, formations and encounters, with the model
  preview.
- **Kernel tables, text and dialogue**: items, abilities, equipment, shops, the sphere grid's
  data, every message table, with the languages side by side.

Edits are saved as an ffx-rust **file mod** in FFXU's mods folder (`mods/<mod>/files/<archive
path>`), never into the game folder; the game reads them from the next map load or start.

## 11. Plugins and content (R5)

### 11.0 Lua mods (the main mod API; section 2a)

A mod is a folder in `mods/` (data folder) with `mod.toml` (id, name, version, API version,
entry script, enabled) and Lua scripts, run by an embedded Lua (MoonSharp, pure C#, MIT, works
under Mono and IL2CPP) with a sandboxed API: the game's state (read), events (update, frame, map
loaded, battle start and end, menu opened), requests (devsave, battle, map jump, speed), UI
(overlay panels, menu entries, console commands), settings (TOML with hints), content
registration (11.2). **Live reload**: a changed script reloads at the next frame without
restarting the game; a mod's errors are shown in the overlay and disable only that mod. When the
C# game (C-track) owns a subsystem, its state and hooks become available to Lua too. Fahrenheit
compatibility is not a goal.

### 11.1 Code plugins (secondary)

A plugin is a folder in `plugins/` (data folder) with `plugin.toml` (id, name, version, API
version, assembly, enabled) and its .NET assembly, loaded at start in its own load context
(Mono). Plugins reference `FFXU.Modding` only:

- life cycle (`Load`, `Unload`), settings (TOML with hints, shown in the plugin window),
- events: each snapshot, each frame, map loaded, battle start and end, menu opened,
- the game's state (the snapshot API) and requests (devsave, battle, map jump, speed),
- the UI: overlay panels, menu entries, the console's commands,
- content registration (11.2),
- **hooks** on the game's functions by address, as ffx-rust's mod API (a chain per function,
  `Next()` calls the original, arguments and results, calling game functions, game memory),
  exposed through the C ABI (`ffxu_hook_*`) with the calls on the game's threads.

ffx-rust's own mods (`mods/<id>`, file mods and .NET code mods) load through the core's mod
loader while the native core runs the game. A sample plugin ships with the API docs.

### 11.2 Content packs

Asset bundles (Unity AssetBundles, built with the FFXU content SDK: a Unity project template)
that register replacements by the game's ids (`map`, `chr`, `effect`, `ui`, `audio`, `movie`),
with a load order, as gd-ffx's mod packs. FFXU's own generic content (section 7.5) is a
built-in pack.

## 12. Performance (R1)

- Budgets at 1920x1080, remastered High, on the target hardware: frame mean at most 6.5 ms
  (above 150 fps mean), the 1 % low above 100 fps, no frame over 33 ms outside map loads; map
  loads in the background with the last frame held (gd-ffx's model).
- The game core is not in the frame: it runs 30 updates a second on its own threads (measured
  9-16 ms of a 33 ms update on Windows). Unity's main thread per frame: snapshot copy and decode
  only when the update changed, bone posing in jobs (Burst), no allocations per frame.
- Rendering: GPU Resident Drawer and SRP batcher for the static maps, instancing, LODs for
  recreated assets, occlusion culling where the maps are large.
- The bench mode (`--bench <scene>`) records fps, frame mean, p50, p99 and worst, CPU and GPU
  times, draw calls, memory, for the scenes Besaid beach, Luca (save 22), a battle, Besaid walk,
  and a 2D room; results in a JSON file and in the overlay.

## 13. Distribution (R3)

- Windows x64 player (Mono scripting backend; IL2CPP cross-builds from Linux are not supported,
  revisit with a Windows build machine) with `ffx_unity_core.dll` and `ffxu.exe`, zipped; an
  optional installer later (open question 9). Linux x64 player the same way.
- The package holds no file of the game and no data derived from it; a release check scans the
  package for archive paths and the game's file signatures.
- Version, licence notices and the third-party notices in the package.

## 14. Verification

- **Reference oracle**: gd-ffx built and run headless here produces the classic and remastered
  pictures of every developer save (`docs/reference-oracle.md`); FFXU's classic path is compared
  per save (mean absolute difference under a tolerance set per map), its remastered path is
  reviewed by eye with the pictures side by side.
- **Self-checks** in the player (`--selftest`, `--selftest-besaid`, `--selftest-battle`,
  `--selftest-menu`, ...), ported from gd-ffx, run headless under Xvfb in CI-like scripts.
- **The sweep**: every developer save loads, shows its map and characters, and passes its checks.
- **Tests**: EditMode tests for the pure code (reader, math, path-finding, layout), PlayMode for
  the views with recorded snapshots; Rust tests for the library (with and without game data).
- **Beta checklist** (R4): the story playable start to end through the sweep's saves and the
  self-checks; no crash or stuck state in a soak of each area; every screen usable by mouse,
  touch, keyboard and pad; budgets met; first run on a clean user.
- **Showcase list**: Besaid (beach, village, temple), Luca, Kilika, the Moonflow, Macalania,
  Bevelle, Zanarkand, a battle, an aeon summon, the sphere grid, the room graph.

## 15. Milestones

| M | Content | Requirements |
|---|---|---|
| M0 | toolchain, repository, rules, research (done 2026-12-03) | — |
| M1 | the native library (C ABI), importer, `ffxu`, Windows cross-build; reference oracle | R9 |
| M2 | Unity scaffold, interop, `GameHost`, snapshots, input, audio; Besaid boots in Unity | — |
| M3 | classic path: maps, characters, 2D layers, materials, effects, cloth; Besaid matches the reference | R4 |
| M4 | native UI screens, battles, movies, saves; the sweep passes in Unity | R4, R6 |
| M5 | remastered path: PBR, lights, GI, water, post, quality presets; budgets met | R1, R2 |
| M6 | 2D rooms in 3D (all), sphere grid rebuild, mouse and touch everywhere | R10, R11, R12 |
| M7 | skips, settings, launcher, first run and Steam detection, packages | R3, R6, R7 |
| M8 | developer interface: overlay, inspectors, room graph, warp, console | R8 |
| M9 | editors: scripts, story, enemies, tables, text | R13 |
| M10 | mod API: live-reloaded Lua mods, content packs, a sample mod | R5 |
| M11 | polish and showcase: dressing and looks for the showcase list, local remade content packs, beta checklist, video | R2, R4 |

A second track runs beside M3-M11 (section 2a): **the C# game (C-track)**.

| C | Content |
|---|---|
| C0 | `FFXU.Game` solution (.NET Standard 2.1, no UnityEngine in the core); Atel#'s bytecode and archive layers brought in and retargeted; readers for kernel tables, text, saves; tests against ffx-rust's readers on the player's archive |
| C1 | the shadow harness: C# subsystems fed the same inputs as the native core each update, their state diffed against the snapshot; a report per developer save |
| C2 | the Atel VM in C# (events, then battle AI), in shadow until it matches the sweep |
| C3 | saves read and written in C# (round trip byte-exact against the game's) |
| C4 | battles, menus' logic, field movement in C#, each switched over when its shadow run matches |
| C5 | the game state on ECS; ffx-rust's core no longer needed at run time |

Lanes (parallel, file-owned, each with an independent review and fix stage) are planned per
milestone in `docs/superpowers/plans/`.

## 16. Risks

| Risk | Mitigation |
|---|---|
| ffx-rust and gd-ffx move fast upstream | submodules pinned; upgrades are deliberate lanes with the sweep as the gate |
| the ABI port drifts from gd-ffx's behaviour | same function names; reference oracle; gd-ffx's self-checks ported |
| handedness mistakes | one conversion helper with tests; winding flipped in the importer only |
| classic colour mismatch in linear Unity | gamma-space intermediate target; oracle diffs per map |
| cutscene skip leaves a bad state | the skip plays the scene fast instead of jumping; choices stop it |
| 2D-to-3D rebuilds look poor | generated rebuild as a base; authored scenes for the showcase rooms |
| room lock state not derivable for every exit | shown as "unknown", never guessed; analysis improves over time |
| Mono hook calls on game threads are slow or unsafe | hooks are opt-in, documented as game-thread code; the managed calls are batched where possible |
| memory on the build machine (shared, 18 GB cap) | `tools/capped.sh`, at most two heavy jobs per lane |
| Unity Personal licence limits | none known for this scope (splash optional in Unity 6); open question 1 |
| the game's content leaking into the repository or package | rules, privacy check, release check, `.gitignore` for game formats |
