ready 638ff4a3c

# B574 release-package report

Lane head with all work: `638ff4a3c` (ffxu-dev `68657c2ae` merged in cleanly at `c012bd6cd`, docs only; then the GitHub
release step). This report is the commit after it.

## Outputs (main tree, `.scratch/release-package/0.1.0/`)

| File | Size | SHA-256 |
| --- | --- | --- |
| `FFXUnity-0.1.0-windows-x64.exe` | 48.6 MB | `7144dea9fc017ed1f373daae267db0ce74de1ed3d8aac13b5391a3c29a82a582` |
| `FFXUnity-0.1.0-linux-x64` | 74.0 MB | `30bd31674defc9f46c3ca907ce34c71d7079a5e2ca5bfcfa0ffac159f6d163e3` |
| `FFXUnity-0.1.0-windows-x64.zip` | 62.7 MB | `14e437c34597874aff3ee51412900de3a64a7d6463eb10462e83a0673ebb8ec6` |
| `FFXUnity-0.1.0-linux-x64.zip` | 118.6 MB | `cdb7f35bef2dc3477f016cfa2d5f4dc8f2dce48b9ce05f41891ae15fcaf43665` |
| `README.txt`, `SHA256SUMS`, `RELEASE-NOTES.md` | | |

- Windows (Mono player): 270 files, 191,986,488 bytes unpacked, payload 50,538,093 bytes zstd, build id
  `0.1.0-win-9473929ee3ad`.
- Linux (IL2CPP player): 105 files, 371,587,173 bytes unpacked, payload 77,050,661 bytes zstd, build id
  `0.1.0-linux-918f59c3b496`. IL2CPP symbols (2.5 GB) stay outside the player folder.
- Made by `tools/package.sh 0.1.0` (one full build run, then `--no-build` reruns after the two package.sh fixes and
  the release step; same build ids each time). The last rerun (19:11-19:15, `package-0.1.0-d.log`) left both single
  files byte-identical to the ones tested below; only the zips' hashes changed (zip entry times).
  `sha256sum -c SHA256SUMS` is OK for all five files.

## Pictures

None. Every run in this lane was headless (x-boss hidden player, Wine with `-nographics`); there is nothing visual
to show. The owner checks 516/517 cover the on-screen parts.

## Checks and results

- **Census** (package.sh step, both packages): `OK (105 files)` / `OK (270 files)`. It checks that:
  - the zip holds exactly the single file's files;
  - LICENSE, LICENSE-CC0, THIRD-PARTY-NOTICES.md, README.txt, the launcher notices and ffxu-build.txt
    (`number 0.1.0`) are all there;
  - there are no `*DoNotShip*`, `_BackUpThisFolder*`, `.pdb`, `.debug`, `.dbg` or `.scratch` files;
  - every Linux ELF needs at most GLIBC_2.35;
  - no file name or SHA-256 matches a file of the installed game (1,436 game files under 64 MB hashed).
- **Windows DLL**:
  - rebuilt by package.sh with a static CRT;
  - its export list equals the Linux `.so`'s ("the two plug-ins match");
  - the launcher exe is the GUI subsystem (PE subsystem 2: no console window).
- **Launcher crate tests** (`ffxu-launcher`, run by package.sh): all pass. They cover stored and zstd round trips, a
  second run reusing the cache, a bad marker re-extracting, a killed first extract recovering, keeping the newest two
  builds, damaged/truncated/bare packages refused with exit 120, unsafe paths and symlinks refused, and arguments,
  exit code and environment passed through.
- **Linux single file on x-boss (hidden, `xleft.sh run --headless --fresh`, the file synced as `FFXUnity.x86_64`)**:
  - **Run 1** `--no-game`, empty cache:
    - unpacked to `~/.cache/ffxunity/0.1.0-linux-918f59c3b496/`, with the marker holding the full SHA-256;
    - player started about 4.6 s after launch;
    - `FFXU boot ok (release)`;
    - ran until the 120 s limit (`--no-game` idles), then quit cleanly on SIGTERM;
    - log-scan 0 errors.
  - **Run 2** `--selftest-devsave --devsave=7 --assume-focus` (release.sh's smoke):
    - `ffx selftest: PASS (selftest-devsave: developer save 7, map=70 ...)`, exit 0, log-scan 0 errors;
    - cache folder inode and mtime unchanged, so the second start reused it with no unpack;
    - player started about 1.2 s after launch.
    - Both times include tmc's own start-up and have 1-s launch stamps.
- **Killed extract, live, on the real 0.1.0 Linux file** (`FFXU_LAUNCHER_INFO=1`, which unpacks and exits without
  starting the player, scratch cache, no display):
  - SIGKILL at 67 of 371 MB left only `.tmp-0.1.0-linux-918f59c3b496-<pid>`: no build folder, no marker.
  - The next start removed it and unpacked all 105 files (2.56 s), exit 0.
  - The third start printed `reused` (4 ms).
  - The result is byte-identical to an independent `ffxu-pack --extract` of the same file, whose hash checked.
- **Windows exe under Wine 10.0** (private prefix, private Xvfb/bus/runtime dir via isolated-run, `-batchmode
  -nographics --no-game`):
  - unpacked to `%LOCALAPPDATA%\FFXUnity\0.1.0-win-9473929ee3ad\` (270 files plus the marker);
  - started the Mono player, which reached `FFXU boot ok (release)` on the Null graphics device;
  - a second start reused the folder (marker time unchanged, no `.tmp-`);
  - a `+loaddll` trace shows `FFXUnity.exe`, `UnityPlayer.dll` and `FFXUnity_Data/Plugins/x86_64/ffx_unity_core.dll`
    loaded as native modules with no DllNotFound, so the static-CRT DLL loads without a VC++ redistributable in the
    prefix;
  - both runs ended at the run limit (`--no-game` idles).
- **What Wine cannot prove**:
  - a real D3D11/D3D12 device and GPU (Wine ran the Null device);
  - SmartScreen and the unknown-publisher prompt;
  - that no console flashes on real Windows (only the PE subsystem flag was checked);
  - the progress window after ~1 s (turned off in every test);
  - Steam library discovery and the game-folder picker;
  - Defender scanning the unpack.
  - Owner check 516 covers these.
- **`tools/unity.sh check`** after the ffxu-dev merge: `FFXU compile ok`.
- **Cleanup**:
  - x-boss: run folder removed (`xleft.sh clean --all`, 108 MB) and the launcher cache folder removed by exact path
    (it did not exist before this lane).
  - x-left: never used and has no folder.
  - The Wine prefix and the killed-extract scratch folder are deleted.

## GitHub release (not run)

`package.sh`'s last step writes `RELEASE-NOTES.md` and prints the line for the lead (log `package-0.1.0-d.log`):

```
gh release create v0.1.0 --repo clankercode/ffx-unity --prerelease --target PUBLIC_COMMIT_OF_638ff4a3c343 \
  --title FFX\ Unity\ 0.1.0 --notes-file <out>/RELEASE-NOTES.md \
  <out>/FFXUnity-0.1.0-linux-x64 <out>/FFXUnity-0.1.0-windows-x64.exe <out>/FFXUnity-0.1.0-linux-x64.zip \
  <out>/FFXUnity-0.1.0-windows-x64.zip <out>/SHA256SUMS
```

`<out>` is the main tree's `.scratch/release-package/0.1.0`. `FFXU_PUBLIC_SHA=<public commit after sync.sh>` fills
in `--target` (a `--no-build` rerun takes 4 minutes and about 3 GB). Nothing was published from this lane.

## Decisions and why

- **The release line is printed, never run; `--target` is a placeholder unless `FFXU_PUBLIC_SHA` is set** (brief
  update and lead note 2026-12-20): `sync.sh` is the lead's tool and outside the repository, so `package.sh` can't know
  the public commit. A named placeholder can't be mistaken for a real commit. The notes file is `RELEASE-NOTES.md`
  (lead's name; my first version used `release-notes.md`, renamed in `638ff4a3c`).

- **Launcher format:** `[launcher][zstd payload][meta][72-byte trailer FFXUPKG1…FFXUEND1]`. The trailer is read from
  the end of the file, so the launcher needs no knowledge of its own size; same code for Linux and Windows.
- **zstd through ruzstd (pure Rust, MIT) for decoding, the `zstd` CLI only at package time:** no GPL/LGPL code in the
  shipped file (rules out 7-Zip SFX), no C toolchain for the Windows cross-build. The packer is never shipped.
- **Build id = `<ver>-<linux|win>-<12 hex of the payload SHA-256>`:** a new build always gets a new folder; the same
  bytes always reuse one. The marker `.ffxu-complete` holds the full hash and is written last; extraction goes to a
  `.tmp-*` folder that is renamed into place, so a killed extract never looks complete (tested, and live above).
- **Keep the newest two builds** (`FFXU_LAUNCHER_KEEP`, default 2); never prunes the one being started or a `.tmp-`
  folder another launcher is still writing (all of it runs under one cache lock; review correction).
- **Exit code 120 on a launcher error** (bad/truncated package, no space), with a message box (Windows) / stderr +
  zenity if a display is there (Linux); otherwise the player's own exit code is returned unchanged.
- **Progress after ~1 s only:** a small native window on Windows; a terminal line or a zenity progress window on
  Linux. `FFXU_LAUNCHER_NO_GUI=1`, `-batchmode`, `-nographics` or no display turn the window off (used by every
  test and run in this lane).
- **Linux player IL2CPP, Windows Mono** (brief; Unity cannot cross-build Windows IL2CPP from Linux).
- **Portable Linux plug-in (`tools/native.sh … linux-portable`):** the normal `.so` is linked against this
  machine's glibc 2.43 and would not load on the Steam Deck (SteamOS glibc 2.41) or older desktops. The release build
  links with Unity's own LLVM 15 + glibc 2.35 sysroot (the same one IL2CPP uses), checked by `native.sh`: "portable
  plug-in needs at most GLIBC_2.35".
- **Windows DLL with a static CRT** (`+crt-static`): no VC++ redistributable needed on the player's PC. The DLL is
  rebuilt by `package.sh` every time and its export list compared with the `.so`'s, so a stale DLL can't ship.
- **README placeholder `{VER}`** (not `@VER@`): the privacy check reads `@…@` as an e-mail address.
- **Licences:** the README says FFXU's own code is Unlicense OR CC0 (as README.md/LICENSE say; my first draft wrongly
  said MIT OR Apache), with ported gd-ffx/ffx-rust code MIT OR Apache-2.0. The launcher's crate notices ship as
  `licenses/launcher/THIRD-PARTY-NOTICES.md`.
- **package.sh never ends silently under `set -euo pipefail`** (99982d195): the first full run died with no message
  right after the Windows launcher build, because `objdump -p | awk '{…; exit}'` closed the pipe early (SIGPIPE, 141).
  The awk now reads to the end, and the census GLIBC pipeline tolerates empty greps.
- **Census sorts and compares under `LC_ALL=C`** (0fee38501): the second run's census printed `comm: … not in
  sorted order` (sort and comm used different collations), which could hide a game-file name or hash match. The
  rerun has no such line and both packages are still OK.
- **Tests used the real per-user cache location** (`~/.cache/ffxunity` on x-boss): xleft runs pass no environment
  through, so `FFXU_LAUNCHER_CACHE` could not be set there. The folder did not exist before the lane and was removed
  by exact path afterwards.
- **Live killed-extract test ran the launcher directly on this machine with `FFXU_LAUNCHER_INFO=1`:** this unpacks
  and exits without ever starting the player, so the "players only through xleft.sh" rule is kept; no display, scratch
  cache.
- **Owner checks 516 (Windows exe on a Windows PC) and 517 (Linux file on the Deck/desktop).**
- **Code signing and Windows IL2CPP:** written up in `docs/building.md` "Release packages", not done.
  - **Signing options:**
    - Azure Artifact Signing (formerly Trusted Signing) costs about USD 9.99/month but is for US/Canada individuals
      only.
    - OV certificates cost about USD 100-300/year and build SmartScreen reputation slowly.
    - EV certificates have not skipped SmartScreen reputation since 2024.
  - **Sources:**
    - learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options
    - licenseseat.com/azure-trusted-signing
    - onesign.sg/blog/industry-news/code-signing-certificate-prices-2026
    - my-ssl.com/learn/azure-trusted-signing-vs-code-signing-certificate
    - gdgsoft.com/faq/azure-trusted-signing-cost-effective-exe-code-signing
  - **Windows IL2CPP** needs a Windows machine (Unity cannot cross-build it); until then Windows ships Mono.

## Incidents

- **Zenity window on the desktop:** an early launcher test, before `FFXU_LAUNCHER_NO_GUI` existed, opened a zenity
  progress window on this machine's desktop. I stopped it by its exact PID within seconds. The fix is the NO_GUI rule
  above (env var, `-batchmode`/`-nographics`, or no display), and every later test set it.
- **Memory rule broken twice:**
  - Once earlier: a native build started under 10 GB available.
  - Once now: the second, 90 s Wine `+loaddll` run started at 8 GB available.
  - Both finished without trouble; the Unity check waited for 11 GB.
  - The lead later said the 10 GB gate is for local Unity jobs; a `--no-build` repack needs about 3 GB.

## Left for later

- A real-Windows run, owner check 516: GPU, SmartScreen, no console, the progress window, the Steam game picker.
- A Steam Deck run, owner check 517.
- Signing, when the owner chooses a route.
- Publishing v0.1.0 (the lead, with the printed line, after `sync.sh`).
