# FFX Unity (FFXU)

A Unity front end for FINAL FANTASY X that runs on your own copy of the game. The game code runs in
[ffx-rust](https://github.com/yutamago/ffx-rust) (a reimplementation of the game's engine) and the bridge ported
from [gd-ffx](https://github.com/yutamago/gd-ffx). FFXU draws the world, the battles, the menus and the effects in
Unity with a modern renderer, at well over 100 frames a second.

**This repository contains no game data.** Every model, texture, sound, movie and line of text comes from your own
installed copy of the game at run time. You need to own *FINAL FANTASY X/X-2 HD Remaster* on Steam to play.

Status: active development (progress builds roughly hourly). Expect rough edges.

## What it adds

- **Two looks, switched live with F7:** *Classic* (the game as it was drawn) and *Remastered* (new lighting,
  shadows, ambient occlusion, water, reflections, foliage, fire, pyreflies, anti-aliasing, upscalers).
- **High frame rates:** the game runs at its own pace while FFXU blends every moving thing between game updates,
  so the picture is smooth at any refresh rate. Game speed ×0.25 to ×16 (`[` and `]`), with sound kept at its pitch.
- **New UI in UI Toolkit:** PC menu, battle HUD and menus, shop, party picker, Sphere Grid, map and minimap, saves
  and loads anywhere, toasts, damage numbers; full mouse support.
- **Quality of life:** skip logos, the intro and any cutscene or movie; cloister skips; click to move; first- and
  third-person cameras; encounter counter and more.
- **Developer tools:** a 3D room graph with room warp (`~`), the Atel script viewer, enemy and kernel text editors,
  frame-time panels (F9), the developer overlay (F12) and many self-checks.
- **Lua mods:** hot-reloaded mods that read the game's state and draw their own UI. See
  [docs/modding.md](docs/modding.md) and the samples in [samples/mods/](samples/mods/).

## Playing

There are no published release downloads yet; build it as below. On first start FFXU looks for the game in your Steam
libraries (Windows registry; on Linux `~/.steam`, `~/.local/share/Steam`, Flatpak and Snap). If it can't find it, the
setup screen lets you browse to the folder that holds `FFX.exe`. FFXU only reads the game folder; its saves and
settings live in its own data folder (`--data-dir=` or `FFXU_DATA_DIR` moves it).

## Building

Linux is the development platform; Windows players are built from Linux.

### Requirements

- Git, with submodules: `git clone --recurse-submodules https://github.com/clankercode/ffx-unity.git`
  (or `git submodule update --init` after cloning). `upstream/ffx-rust` and `upstream/gd-ffx` are needed to build.
- [Rust](https://rustup.rs/) through rustup; `native/rust-toolchain.toml` pins the toolchain.
- Unity **6000.3.29f1** (pinned in `unity/FFXUnity/ProjectSettings/ProjectVersion.txt`) with Linux and Windows
  Build Support (Mono), installed through the Unity Hub or the standalone `unity` CLI, and an activated licence
  (Unity Personal works).
- A .NET SDK 8 or newer on `PATH` (fast compile checks; the standalone `game/` libraries use .NET 10).
- Bash, `flock`, and systemd user scopes (the scripts cap CPU and memory through `tools/capped.sh`).
- For headless runs: `xvfb-run`.

### Build and run

From the repository root:

```sh
tools/native.sh build linux          # the native plug-in (Rust): game core + bridge
tools/native.sh install-unity linux  # copy it into the Unity project's Plugins/ folder
tools/unity.sh build linux64         # the player: .build/player/linux64/FFXUnity.x86_64
.build/player/linux64/FFXUnity.x86_64
```

For Windows use `tools/native.sh build windows`, `tools/native.sh install-unity windows` and
`tools/unity.sh build win64` (`.build/player/win64/FFXUnity.exe`). `FFX_GAME_DIR` or `--game-dir=` points FFXU at a
game folder; `tools/find-game.sh` prints the one it finds.

### Develop and test

```sh
tools/unity.sh check                       # compile (fast .NET path, Unity editor fallback)
tools/unity.sh test EditMode "Filter|Names" # EditMode tests, optionally filtered
tools/native.sh clippy                     # Rust lints (warnings are errors)
tools/native.sh test linux                 # Rust tests
tools/game.sh test                         # the standalone C# game libraries (game/)
python3 -I tools/check-privacy.py          # no paths, names or secrets in tracked files
```

More in [docs/building.md](docs/building.md) (builds, players, self-checks, headless runs) and
[docs/dev-tools.md](docs/dev-tools.md) (every developer tool and command-line flag). Tests and self-checks never need
game data unless they say so; checks that do read your game folder read-only.

## Layout

| Path | What it holds |
| --- | --- |
| `unity/FFXUnity/` | The Unity project: runtime (`Assets/FFXU/Runtime/`), tests, bundled Lua mods |
| `native/` | Rust: `ffx-unity-core` (the plug-in: game core, bridge, C ABI), `ffx-import`, `ffx-state-cs`, `ffxu-cli` |
| `game/` | Standalone C# libraries: readers, saves, the Atel VM (a C# port of the game's script interpreter) |
| `upstream/` | Submodules: `ffx-rust` and `gd-ffx` |
| `docs/` | Design notes, formats, the cloister skips, upstream patch write-ups |
| `samples/mods/` | Example Lua mods |
| `tools/` | Build, test and check scripts |

## Licence

FFXU's own code and docs are dual-licensed under [the Unlicense](LICENSE) **or** [CC0 1.0](LICENSE-CC0)
(SPDX `Unlicense OR CC0-1.0`): use whichever you prefer. Code ported from gd-ffx and ffx-rust keeps its
`MIT OR Apache-2.0` licence, and the bundled fonts and libraries keep theirs; see
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

FINAL FANTASY is a registered trademark of Square Enix Holdings Co., Ltd. This project is not affiliated with or
endorsed by Square Enix. It ships no game content; you need your own copy of the game.
