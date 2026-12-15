# Building and checking FFX Unity

Install the standalone Unity CLI (`unity` on `PATH`) and sign into it. Install the Editor version pinned in `unity/FFXUnity/ProjectSettings/ProjectVersion.txt` (Unity 6000.3.29f1) with Linux x64 and Windows Build Support (Mono). Unity Personal can run the headless Editor after activation. Start it through the Unity CLI, not the Editor executable. Use a .NET SDK 8 or newer on `PATH` for the fast compile check. The scripts currently target Linux development hosts with Bash, `flock` and the project's `tools/capped.sh` systemd user slice.

From the repository root:

```sh
tools/unity.sh check         # quick dotnet compile when the generated projects are current; Unity editor fallback
tools/unity.sh test          # Unity Test Framework, EditMode
tools/unity.sh test PlayMode # Unity Test Framework, PlayMode
tools/unity.sh build win64   # .build/player/win64/FFXUnity.exe
tools/unity.sh build linux64 # .build/player/linux64/FFXUnity.x86_64 (reused for C#-only changes when possible)
tools/unity.sh settings      # effective PlayerSettings and graphics API defaults
```

Tests write NUnit XML reports to `.scratch/`. Editor runs are serialized by `.scratch/unity.lock` and use the shared memory cap. Logs and built players are local-only. Standalone uses Mono and .NET Standard 2.1, with default graphics APIs and both input backends (for IMGUI compatibility). The Unity splash screen is disabled in PlayerSettings; Unity 6000.3.29f1 with a Personal licence preserved that setting in both standalone players.

Builds are dev by default (including progress builds), with the compact FPS HUD on.
Use `FFXU_RELEASE=1 tools/unity.sh build linux64` (or `win64`) to compile a
release-flavor player with the HUD off by default. This does not change project
settings or Unity's Development Build setting. While playing, `-` toggles the HUD;
`--fps` and `--no-fps` override the default for one run; `--fps-card=ticks,time` opens the card on a
tab and view (see [dev tools](dev-tools.md)). F9's detailed frame panel
supersedes the compact HUD. Automated and reference screenshot runs never show it.

The headless boot check needs no game files:

```sh
timeout 60 tools/capped.sh nice -n 10 .build/player/linux64/FFXUnity.x86_64 -batchmode -nographics -quit \
  -logFile "$PWD/.scratch/boot.log" --no-game   # logs "FFXU boot ok", exits 0 in a few seconds
```

A player ignores Unity's own `-quit`; `Boot` honours it in batch mode and quits after two frames (exit 1 if the game failed to start), unless the native game started or a self-check flag (`--selftest*`, `--bench`, `--shot`, `--ux-shots`, `--world-frame-times`) is given: those end with their own exit code. Players still run under `timeout`. `--no-game` keeps a set `FFX_GAME_DIR` from starting the game. Give `-logFile` an absolute path: a player resolves a relative one against its own folder.

## Fast iteration

```sh
tools/unity.sh csproj      # run once and after source files, asmdefs or package references change
tools/unity.sh quickbuild # fast .NET check against Unity-generated project files
tools/check-all.sh        # quickbuild, Unity compile, EditMode tests, privacy check
```

`quickbuild` compiles with C# 9, matching this Unity version, under the checkout's light `.scratch/quickbuild.lock`; it takes no machine-wide build or Unity slot. `check` uses the same quick path when the generated project files' stamp is current and falls back to the editor when they are stale (new/removed source files, asmdef, package or project-setting changes), saying why. `FFXU_UNITY_CHECK_MODE=quick|editor` forces one path; the default is `auto`. A quick compiler error is reported directly and is not hidden by an editor fallback. `csproj` writes the stamp used by `check`; run it after adding or removing source files or changing asmdefs/packages so the first quick check does not have to fall back. While an interactive editor has the project open, the editor commands run in a mirror (`.scratch/unity-mirror/`); the mirror is shared, so `quickbuild` first copies your sources into it again (another lane may have synced its own since your `csproj`). Use `FFXU_UNITY_SOURCE=head` to check only what is committed. The quick path does not import Unity assets or replace the Unity compile/test before handing off a change. The generated `.csproj`, `.sln` and `.slnx` files and build products are ignored.

A Linux player build reuses the previous player when only C# file contents changed: `dotnet` rebuilds the generated projects and only the changed managed DLLs are copied into the existing Mono player. `tools/unity.sh build linux64 --scripts-only` requires that path; `--full` forces the full Unity build. Assets, asmdefs, package/project settings, release defines or a non-Mono backend need the full build. `tools/test-box.sh (not published) sync` checksums the player tree, so a scripts-only build transfers only the changed DLLs and the native plug-in only when its bytes change.

To keep a batch Editor open for CLI commands, run `tools/unity.sh open` in a separate terminal. It holds the Editor lock until closed; do not run another Editor command that starts a process while it is open. From a second terminal:

```sh
unity status --project-path unity/FFXUnity --until-ready
unity recompile --project-path unity/FFXUnity
unity command --project-path unity/FFXUnity
unity close unity/FFXUnity
```

These live commands require the Unity Pipeline package already declared by the project; unlike `check`, they do not start fresh Editors.

## Native plug-ins

The boot smoke test does not require game files or native binaries. For running native game code, `tools/native.sh install-unity linux` and `tools/native.sh install-unity windows` install platform artifacts below `unity/FFXUnity/Assets/FFXU/Plugins/`. The binary files are ignored and must not be committed. The tracked PluginImporter settings select the matching x64 target:

| Asset path below `Plugins/` | Any Platform | Editor | Standalone |
| --- | --- | --- | --- |
| `Windows/x86_64/ffx_unity_core.dll` | Off | Windows, x86_64 | Windows x86_64 only |
| `Linux/x86_64/libffx_unity_core.so` | Off | Linux, x86_64 | Linux x86_64 only (no ARM64) |

Do not enable another platform for either binary. Build exports follow the selected plugin import settings.

## Running the game

Use a read-only FINAL FANTASY X/X-2 HD Remaster Steam installation. `--game-dir=`
overrides `FFX_GAME_DIR`. FFXU's saves and settings go to `documents/` under
`--data-dir=`, `FFXU_DATA_DIR`, or Unity's `Application.persistentDataPath`, in
that order. Use distinct data directories for automated runs and normal play.

```sh
tools/native.sh build linux && tools/native.sh install-unity linux
tools/unity.sh build linux64
export FFX_GAME_DIR="${FFX_GAME_DIR:-$(tools/find-game.sh)}"
mkdir -p .scratch/b1
FFX_NO_STEAM=1 tools/capped.sh nice -n 10 tools/headless-env.sh xvfb-run -a \
  .build/player/linux64/FFXUnity.x86_64 -batchmode -logFile "$PWD/.scratch/b1/selftest.log" \
  --data-dir="$PWD/.scratch/b1/selftest-data" --selftest
FFX_NO_STEAM=1 tools/capped.sh nice -n 10 tools/headless-env.sh xvfb-run -a \
  .build/player/linux64/FFXUnity.x86_64 -batchmode -logFile "$PWD/.scratch/b1/devsave.log" \
  --data-dir="$PWD/.scratch/b1/devsave-data" --selftest-devsave --devsave=7
```

**Sound in automated runs.** A headless run (`-batchmode`, a null graphics device, or a self-ending flag such
as `--selftest*`) is muted by default: the game's mix still runs at its normal pace and Unity is handed
silence. The log says `FFXU audio: muted (headless)`. `--audio` (or `--unmute`) turns sound on for such a run.
`--mute` goes further: the game's audio is never attached and the core paces itself by the wall clock. The
sweep and the benchmarks use it. Checks that need the mix (`--selftest`, `--selftest-audio`) fail under it, so
don't pass `--mute` to them.

**Every automated player run goes through `tools/headless-env.sh`.** Unity's own engine audio (FMOD)
starts before any of FFXU's code runs, so FFXU's mute flag can't stop it opening a device. With no
PulseAudio it falls back to ALSA, which probes every sound card and, through the desktop's runtime
folder, can reach the machine owner's live PipeWire session. It has also hung a player at start-up. The
script gives the run a private, empty runtime folder and points PulseAudio, PipeWire, Wayland and D-Bus at
nothing. It also gives ALSA a configuration with no PCM devices (`tools/null-alsa.conf`, empty on
purpose), so the engine falls back to its own paced, silent output. Audio timing stays real-time:
`--selftest-audio` pulls about 240,000 frames in 5 s with no underruns, as on a desktop. A traced boot
touches nothing under `/run/user` and opens only the sound card's control device, about 16 times, never a
PCM. Don't use an ALSA `type null` device instead: it takes samples at once and runs the mixer about 20
times too fast, which breaks every timing-dependent check.

**CPU.** Under Xvfb there is no GPU: Mesa's llvmpipe draws on the CPU and starts one render thread per core.
`tools/headless-env.sh` sets `LP_NUM_THREADS=2` (`FFXU_LP_THREADS` overrides it). `tools/capped.sh` gives each
command its own scope with `CPUQuota=400%` (`FFXU_CPU_QUOTA` overrides it), and `ffxu.slice` holds all of
FFXU's jobs together to 12 cores. `tools/bench.sh` raises the per-run quota for its real-GPU runs, so their
frame times aren't CPU-starved.

`--devsave=N` requests a developer save once an event starts. F12 shows the
developer overlay, F9 the frame times, F10 the options; F1-F4 always reach
the game (its boosters). `[` and `]`, or Ctrl+Shift+Down and Ctrl+Shift+Up,
step the game speed through ×0.25, ×0.5, ×1, ×1.5, ×2, ×3, ×4, ×8, ×12 and ×16, save it like
the Game page's row, and show the new speed for about 1.5 s. They do nothing
while the PC menu or another FFXU screen is open, on the game's name entry, or
in self-ending runs. `--no-game` leaves just the scaffold scene. World and
game UI rendering are not part of this boot check.

`--language=CODE` (jp en fr de it es kr ch) writes the game's `Language=`
into the sandbox's `GameSetting.ini` before the boot. A fresh documents folder
has none, and the game then starts in Japanese. The self-checks and pictures
pass `--language=en` unless they test another language. On every boot FFXU also
writes `Quality=VQ_CUSTOM` and `TextureQuality=TQ_HIGH` into the sandbox's
`GameSetting.ini` (keeping every other line) so the game core always loads the
full top mip level.

`--assume-focus` treats the window as focused throughout. A private Xvfb has
no window manager to give the player focus, and without focus the player
sends the game no input and the game's input devices stay unacquired. Every
self-check that presses keys (menus, battle, UX, saves) passes it under Xvfb.
Never use it for normal play.

With a game folder and no `--devsave`, the player shows the startup autosave
notice, skips the logos, and arrives at the title. `--selftest-title` checks
that the title cursor appears and that touching New Game enters the game's
first New Game choice. Run it without `--devsave`; add `--assume-focus` under
Xvfb. `--ux-shots=DIR` records the title and New Game choice.
