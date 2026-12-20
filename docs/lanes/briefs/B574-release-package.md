# B574 release-package: one self-contained file per platform for the first release

Owner request (chat, 2026-12-20): "as part of getting ready for an initial release, we need to package up
everything into a single exe or zip or whatever. ideally one exe would be nice to keep it all self contained."

## Decisions (lead, owner said decide small things)

- **Deliverables per release:** `FFXUnity-<ver>-windows-x64.exe` (one file), `FFXUnity-<ver>-linux-x64` (one
  executable file), and a plain `.zip` of each player folder as the fallback for anyone whose antivirus or policy
  dislikes self-extracting files. A `SHA256SUMS` file beside them.
- **How one file works:** Unity players can't run from a single file, so ship our own small launcher (Rust, in
  `native/`, MIT/Apache crates only: no GPL/LGPL, so no 7-Zip SFX module) with the player folder appended as a
  zstd-compressed archive. On start it checks
  `%LOCALAPPDATA%\FFXUnity\<build-id>\` (Windows) or `${XDG_CACHE_HOME:-~/.cache}/ffxunity/<build-id>/` (Linux):
  if missing or incomplete (a marker file written last, with the archive hash), extract there (to a temp folder,
  then rename, so a killed extract never leaves a half player); then run the player with all arguments passed
  through, forward its exit code, and stay out of the way (no console window on Windows). Older `<build-id>`
  folders are pruned, keeping the newest two. A progress window/line on the first extract only if it takes more
  than about a second. Same launcher code for both platforms. No AppImage/FUSE needed.
- **Nothing of the game in any package** (as today): verify with a census of the archive contents against the
  game-file rules before publishing. The player still finds the owner's Steam copy through the welcome flow.
- **Player flavour for a release:** `FFXU_RELEASE=1` (HUD off by default). Linux: IL2CPP (owner: IL2CPP for
  production; `FFXU_BACKEND=il2cpp` exists since B78). Windows: Mono for now. IL2CPP for Windows needs a Windows
  build host (Unity can't cross-compile it from Linux); write that up as a follow-up, don't block on it.
- User data stays where it is (Unity's persistent data path), never beside the player, so the extracted folder can
  be replaced freely. Confirm nothing writes next to the executable (logs, mods, settings).

## What is known

- `tools/unity.sh build win64` → `.build/player/win64/FFXUnity.exe` (last built 2026-12-03, stale);
  `build linux64`; `FFXU_RELEASE=1`, `FFXU_BACKEND=il2cpp` (`docs/building.md`, `docs/dev-tools.md` "An IL2CPP
  player"). Win64 and IL2CPP are refused on the remote x-left editor host (B556), so build them here.
- The Windows native DLL (`Assets/FFXU/Plugins/Windows/x86_64/ffx_unity_core.dll`) is from 2026-12-03 while the
  Linux .so is current: `tools/native.sh install-unity windows` (cross-compile; `x86_64-w64-mingw32-gcc` is
  installed, the Rust `x86_64-pc-windows-gnu` target is not yet, so add it with rustup).
- `tools/release.sh NNN slug` builds and checks progress builds into `/data/progress/ffxu/NNN-slug/` (Linux only);
  `--publish` copies. Licence texts: `LICENSE`, `LICENSE-CC0`, `THIRD-PARTY-NOTICES.md`; they must ship inside
  every package (and the launcher's crates' notices).
- The Windows player ships `FFX Unity_BurstDebugInformation_DoNotShip/`: leave it out of packages.

## Do

1. Native: bring the Windows DLL up to date by the normal script and make that part of the release path, so a
   Windows package can never carry a stale DLL (check the DLL's commit/ABI stamp against the .so's).
2. The launcher crate (`native/ffxu-launcher/` or similar) with tests: archive append/find, hash marker, atomic
   extract, prune, argument and exit-code passing, a corrupt/truncated archive refused with a clear message.
3. `tools/package.sh <ver> [--out DIR]` (or a `release.sh --package` step): builds the release players (Linux
   IL2CPP, Windows Mono, `FFXU_RELEASE=1`), refreshes the native DLL/.so, makes the two single files, the two
   zips, `SHA256SUMS`, and a short `README.txt` (what it is, needs your own Steam copy, where saves/settings live,
   how to uninstall: delete the file and the cache folder). Census the contents: no game files, no
   `DoNotShip` folders, no `.pdb`/debug symbols unless chosen, licences present. Print sizes.
4. Checks you can run here: the Linux single file under `xleft.sh` (run the packaged file, not the build folder;
   boot `--no-game` headless, then a developer-save smoke); first run vs second run (extract once, then straight
   in); a killed first extract recovers. Windows: run the packaged exe's headless `--no-game` boot under wine on
   this machine only with `-batchmode -nographics` (no window), and say clearly what wine could not prove. A real
   Windows run is an owner check (or a Windows box, see Not this lane).
5. Docs: `docs/building.md` "Release packages" section; `docs/lanes/OWNER-CHECKS.md` gets "run the Windows exe on
   a Windows PC" and "run the Linux file on the Deck/desktop" items with exact steps.

## Checks

`cargo test` for the launcher; `tools/unity.sh check`; the builds above; the content census; live Linux boot +
smoke through `tools/xleft.sh` with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/release-package`; wine headless boot
log. Put the package outputs under the main tree's `.scratch/release-package/` (never in git, never in
`/data/progress` until the lead publishes).

## Not this lane

Code signing (Windows SmartScreen will warn on an unsigned exe: write up the options and costs only), IL2CPP for
Windows (needs a Windows build host), an installer/Start-menu shortcut, auto-update, publishing anywhere public.
The x-alpha-win VMs belong to another project: do not use them unless the lead says the owner allowed it.

## After landing: first public release (owner, 2026-12-20)

"when you're done with getting a single file release working fully, you can upload it github as an initial
release". The lead does this, not the lane: once B574 has landed and its packages pass the checks (Linux single file
boots and plays a developer save from the packaged file; the Windows exe passes what wine can prove; the content
census is clean), the lead publishes `v0.1.0` (pre-release) on `clankercode/ffx-unity` with `gh release create`:
the two single files, the two zips, `SHA256SUMS`, and notes saying what it is, that it needs your own Steam copy of
FINAL FANTASY X/X-2 HD Remaster, that the Windows exe is unsigned (SmartScreen warns) and less tested than Linux,
and where saves live. The tag points at the public repo's commit for the packaged source (after `sync.sh`). The lane
makes `tools/package.sh` print the exact `gh release create` line, without running it.
