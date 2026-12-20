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

## Release packages

A release is one self-contained file per platform, made by one command from a clean checkout (lane B574):

```sh
tools/package.sh 0.1.0            # outputs in the main tree's .scratch/release-package/0.1.0/
tools/package.sh 0.1.0 --out DIR  # somewhere else
```

It rebuilds both native plug-ins (`tools/native.sh build windows` and `build linux-portable`), checks that the DLL
and the .so export the same `ffxu_` functions, builds the release players into `.build/package-player/`
(`FFXU_RELEASE=1`; Linux IL2CPP, Windows Mono), builds and tests the launcher, then writes:

| File | What it is |
| --- | --- |
| `FFXUnity-VER-windows-x64.exe` | the Windows launcher with the player appended (no console window) |
| `FFXUnity-VER-linux-x64` | the same for Linux (Steam Deck desktop mode and desktops with glibc 2.35 or newer) |
| `FFXUnity-VER-windows-x64.zip`, `...-linux-x64.zip` | the plain player folders, for anyone who would rather unpack by hand |
| `SHA256SUMS`, `README.txt` | checksums; what it is, that it needs the owner's own Steam copy, where saves live, how to uninstall |

`--no-build` re-packs the players already built; `--store` packs without compression (for trying the script).
Each package's `ffxu-build.txt` says `number VER`, so in-game bug reports name the release.

**The census.** Before it finishes, the script unpacks each single file again (with `ffxu-pack --extract`, which
checks the archive's SHA-256), compares the file list with the zip's, and fails on: a missing `LICENSE`,
`LICENSE-CC0`, `THIRD-PARTY-NOTICES.md`, `README.txt` or `licenses/launcher/THIRD-PARTY-NOTICES.md`; any
`*_DoNotShip`/`*BackUpThisFolder*` folder, `.pdb` or debug-symbol file; any file whose name or SHA-256 matches a file
of the game (when `tools/find-game.sh` finds it); any Linux ELF needing glibc newer than 2.35. Every licence file the
notices link to is copied into `licenses/` at the same path.

### The launcher (`native/ffxu-launcher`)

Its own Cargo workspace (no ffx-rust, no game code), MIT/Apache crates only (ruzstd, sha2, libc, windows-sys; notices in
`native/ffxu-launcher/THIRD-PARTY-NOTICES.md`). A package is `[launcher][zstd payload][metadata][72-byte trailer]`.
On start the launcher:

1. finds its payload and its build id (`VER-platform` + 12 hex digits of the payload's SHA-256);
2. if `<cache>/<build-id>/.ffxu-complete` holds that hash, runs the player at once (second and later runs);
3. otherwise, under a lock file, unpacks into a `.tmp-` folder in the cache, checks the hash, writes the marker last and renames the
   folder into place: a killed unpack leaves only a `.tmp-` folder, which the next start deletes before unpacking again;
4. removes older builds, keeping the newest two (`FFXU_LAUNCHER_KEEP`), and never the one it is about to run;
5. runs the player with the same arguments and returns its exit code (120 if the launcher itself fails).

The cache is `%LOCALAPPDATA%\FFXUnity\` on Windows and `${XDG_CACHE_HOME:-~/.cache}/ffxunity/` on Linux
(`FFXU_LAUNCHER_CACHE` overrides it). A progress window shows only if unpacking takes over a second (a Win32 window
on Windows; on Linux a terminal line, or `zenity` when started without a terminal). `FFXU_LAUNCHER_NO_GUI=1`, or
`-batchmode`/`-nographics` among the arguments, keeps every window away (tests and headless runs need this).
`FFXU_LAUNCHER_INFO=1` unpacks if needed, prints the build id, the player path and what it did, and exits. Saves and settings stay where Unity puts them
(the player's persistent data folder), so a new version or a cleared cache keeps them; nothing is written beside the
downloaded file.

### Decisions

- **Linux IL2CPP, Windows Mono.** The owner chose IL2CPP for release builds (owner check 89). Unity builds a Windows
  IL2CPP player only on Windows (it needs MSVC), and this project's builds run on Linux, so Windows stays Mono until
  a Windows build box exists (below).
- **Portable Linux plug-in.** `build linux-portable` links against Unity's glibc 2.35 sysroot, the same one the IL2CPP
  player uses, so the package runs wherever the player does (Steam Deck, Ubuntu 22.04+, Fedora 36+).
- **Static C runtime in the DLL.** `ffx_unity_core.dll` links the MSVC runtime statically, so no VC++ redistributable
  is needed.
- **zstd, not 7-Zip SFX.** 7-Zip's SFX modules are LGPL; the project ships no GPL/LGPL code. zstd level 19 with
  ruzstd (pure Rust, MIT) to unpack.

### Publishing on GitHub (by hand)

`package.sh` never publishes. Its last step writes `RELEASE-NOTES.md` beside the packages and prints the exact
`gh release create v<ver> --repo clankercode/ffx-unity --prerelease ...` line with the two single files, the two zips
and `SHA256SUMS`. The tag must point at the public repo's commit for the packaged source, so run `sync.sh` first and
pass that commit as `FFXU_PUBLIC_SHA=<sha>` (or `--no-build` again with it set). Without it, `--target` prints as
`PUBLIC_COMMIT_OF_<private HEAD>`: not a commit, a reminder to fill it in before running the line.

### Windows IL2CPP (follow-up, not done)

Options, cheapest first:
1. **A Windows build machine** (any Windows 10/11 PC or VM with Unity 6000.3.29f1, Windows Build Support (IL2CPP) and
   Visual Studio Build Tools with "Desktop development with C++"): `tools/unity.sh build win64` with
   `FFXU_BACKEND=il2cpp` run there. Cost: the Windows licence and the machine's time (a first IL2CPP build is about
   13 minutes on the Linux box).
2. **A hosted Windows CI runner** (e.g. GitHub Actions `windows-latest`) with a Unity licence activated on it. Cost:
   runner minutes, and the Unity licence seat; the game files never go to CI (the build needs none).
3. **Stay on Mono for Windows.** Works today; about 7% slower in the B78 measurement (332 vs 357 fps, Classic Besaid).

### Code signing (write-up, not done)

An unsigned exe gets the SmartScreen "Windows protected your PC" warning; the README says to choose "More info" then
"Run anyway". Options (prices as of 2026-12):
- **Azure Artifact Signing** (formerly Trusted Signing): about US$10 a month (Basic, 5,000 signatures). Individuals
  only in the USA and Canada; organisations need about three years of verifiable history. Signs from CI with
  `signtool` or the GitHub Action.
- **An OV code-signing certificate** from a CA: roughly US$100-300 a year, on a hardware token or cloud HSM;
  certificates now last at most 460 days.
- **EV certificates** no longer skip SmartScreen (since 2024); they cost more and gain nothing here.

None gives instant SmartScreen trust: reputation builds as signed releases are downloaded. The Linux file needs no
signing; `SHA256SUMS` covers both.
