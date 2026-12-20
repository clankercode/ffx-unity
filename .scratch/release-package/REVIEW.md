land with follow-ups
reviewed head e1b4ff28e

# B574 release-package review (Opus, effort high)

Reviewed `git diff ffxu-dev...HEAD` from bbfef0d9b (code 638ff4a3c): the one-file launcher crate
(native/ffxu-launcher), tools/package.sh, the portable Linux plug-in and static-CRT Windows DLL in tools/native.sh,
docs. The lane's work is sound; the blocking problem was **build paths baked into every shipped binary**, fixed here.
The 0.1.0 files already made must **not** be published (see "Publish").

## Findings

### Blocking (fixed)

1. **Local paths in the shipped files.** The leak census I added to package.sh fails on the lane's own 0.1.0 output:
   - both single-file launchers: 11 Cargo-home paths each (panic locations survive `strip = true`);
   - Linux: `GameAssembly`'s global-metadata.dat (`[CallerFilePath]` strings) and libffx_unity_core.so;
   - Windows: 10 FFXU.* DLLs (Mono PDB path + `[CallerFilePath]`), MoonSharp.Interpreter.dll, ffx_unity_core.dll.
   These are the user's home and project paths; the brief and RULES forbid them in anything public.
2. **package.sh did not refuse a dirty tree** and built the players from the working tree, so uncommitted edits could
   ship under a commit's name. It now refuses tracked changes and builds the players from HEAD
   (`FFXU_UNITY_SOURCE=head`).
3. **`--no-build` trusted any existing plug-in.** The stale-DLL check only compared file times. It now reads the
   plug-in's `.rev`, requires it to be a commit, and refuses if native sources, tools/native.sh,
   tools/ffx-rust-source.sh or docs/upstream changed between that commit and HEAD (the launcher crate excluded).
4. **The printed `gh release create` line left README.txt out** while SHA256SUMS lists it, so a downloader's
   `sha256sum -c SHA256SUMS` failed on one line. It now uploads README.txt too.
5. **RELEASE-NOTES.md lacked uninstall, licences and the trademark line** the prompt requires. Added.
6. **`cargo clippy --all-targets -- -D warnings` failed** on toolchain 1.100 (3 lints). Fixed.

### Not blocking (noted, follow-ups)

- Launcher: Windows reserved names (`CON`, `NUL`, `COM1`…) in entry names are not refused (only our own packer
  writes packages, so no real case; harmless failure if one appears).
- Launcher: the hash is checked as the stream ends, so a crafted (or badly damaged) package can write up to its
  header's declared size into `.tmp-*` before failing; the folder is removed after. Memory stays bounded.
- Prune does not know which builds are running: with the default keep of 2, starting a third version while an older
  one still runs deletes the older one's folder on Linux (open files survive, later loads fail; Windows refuses the
  delete and retries next launch). Rare.
- `FFXU_LAUNCHER_CACHE` is not required to be absolute; a relative value is used relative to the working directory.
- REPORT claimed `.tmp-` folders "younger than an hour" are spared; the code has no such rule. The single cache lock
  covers the case that matters (another launcher writing), so only the sentence was wrong; corrected in REPORT.md.
- Windows: the launcher waits on the player (GUI subsystem, spawn + wait + exit code); killing the launcher leaves the
  player running (no job object). Linux `exec`s, so signals, Ctrl-C and the exit code are the player's own.
- THIRD-PARTY-NOTICES.md covers the launcher's crates in full (all MIT/Apache-2.0/BSD/Zlib; ruzstd MIT text present;
  `self_cell` is "Apache-2.0 OR GPL-2.0-only", taken under Apache-2.0) but the plug-in's ~140 crates are only
  "listed with their licences in native/Cargo.lock". A generated per-crate notice (cargo-about or similar) should
  ship with 0.2.0. None of them is GPL/LGPL-only.
- Census limits (answering the prompt): files of 64 MB or more are not hashed (names still compared); a renamed game
  file is caught only by hash, so a renamed file over 64 MB would pass; files inside Unity bundles/`.assets` are not
  opened. Mitigations: the project's build guard keeps game data out of Assets, StreamingAssets holds mods only, and
  the 0.1.0 census found 0 matches over 1,436 hashed game files. Worth extending to bigger files in time.
- tools/native.sh: the Windows `+crt-static` change applies to normal dev Windows builds too (wanted: one DLL shape);
  the Linux dev build is unchanged (portable flags only under `linux-portable`).

## Safety checks (prompt items 1-3)

- Path traversal: `safe_rel` refuses empty, absolute (`/`), `\`, `:` (drive letters, ADS), NUL, and empty, `.` or
  `..` components; the player path in meta goes through it too. Entries are only dirs or files (no symlink or hard
  link kind); files are opened `create_new`, so nothing is written through an existing path. The packer refuses
  symlinks in the player folder. Tests cover `../escape`, truncated, corrupt and bare packages and symlinks.
- Trailer/meta: fixed 72-byte trailer; offset + payload + meta + trailer computed with `checked_add` and must equal
  the file length; meta ≤ 4096 bytes. Archive: entry count and per-file sizes checked against the header totals, path
  length is u16, a 1 MiB copy buffer: no allocation from an unchecked length.
- The payload SHA-256 is checked over the compressed stream before `.ffxu-complete` is written; the marker (holding
  the hash) is written and synced last, then `.tmp-<id>-<pid>` is renamed to `<id>`.
- Concurrency: one exclusive `cache/.lock` is held for check, unpack, rename and prune, so two launchers never unpack
  at once; the second one finds the marker and reuses. The target folder is removed first if it lacks the right
  marker, so the rename never lands on an existing folder (Windows-safe).
- Prune runs under the same lock, skips dot-names (`.lock`, `.tmp-*`) and the current build, touches only folders
  holding a marker, keeps the newest `FFXU_LAUNCHER_KEEP` (default 2) and stays inside the cache folder;
  `remove_dir_all` does not follow symlinks. Root: `FFXU_LAUNCHER_CACHE`, else on Windows `%LOCALAPPDATA%\FFXUnity`,
  else absolute `XDG_CACHE_HOME`/ffxunity, else `$HOME/.cache/ffxunity`; none set → exit 120, nothing touched.
- Passing through: arguments via `args_os` (non-UTF-8 kept), working directory and environment inherited (plus
  `FFXU_LAUNCHER`); Linux `exec`s, so the exit code and signals (Ctrl-C) are the player's; Windows keeps the full
  32-bit exit code. With `-batchmode`/`-nographics` no progress window. `-logFile` is the player's own.

## Fixes (commits on lane/release-package)

| Commit | What |
| --- | --- |
| 50e05faf7 | clippy `-D warnings` clean on 1.100 (sort_by_key + Reverse, checked_div, collapsed if-let chain) |
| d9c24008f | tools/native.sh: `--remap-path-prefix` for the Cargo home and checkout in linux-portable and Windows builds; the GLIBC check fails when it finds no versions (it used to pass silently) |
| a57ad8300 | package.sh: refuse a dirty tree; players from HEAD; `--no-build` refuses a plug-in built from older native sources; launcher built with the remap; launcher GLIBC ≤ 2.35 and no-path checks; leak census over every packaged file (home, checkout, shared paths, user name, machine names as whole words); notes gain uninstall, licences, trademark; gh line uploads README.txt |
| 7d22ef4c5 | BuildChecks.cs: release builds (`FFXU_RELEASE=1`) compile C# with `-pathmap:<project>=.` for that build only, restored after (ProjectSettings unchanged on disk) |
| d296cc2e9 | REPORT.md: the prune sentence matches the code |
| e1b4ff28e | merge ffxu-dev (15 commits, none touching package/launcher files); OWNER-CHECKS conflict kept both 516-517 and 518, and 516 now points at the post-review rebuild |

## Checks

- `cargo test --release` (native/ffxu-launcher): 11/11 pass (20.1 s).
- `cargo clippy --all-targets -- -D warnings`: clean after 50e05faf7 (3 errors before).
- Planted cases on a copy of the real 0.1.0 Linux single file, scratch cache, `FFXU_LAUNCHER_NO_GUI=1`:
  - truncated by 1000 bytes → exit 120 "no package trailer", cache empty;
  - one byte flipped mid-payload → exit 120 "checksum mismatch", only `.lock` left (no `.tmp-*`, no build);
  - intact copy → exit 0 with `FFXU_LAUNCHER_INFO`, 105 files, 371,587,173 bytes.
- Launcher rebuilt with the remap: 0 local paths (`strings` for home/data paths, user name, x-boss/x-left/xsm), Cargo
  paths now `/cargo/registry/...`, newest GLIBC 2.34.
- Leak census on the lane's unpacked 0.1.0 files: FAILS as intended (list above), i.e. those files have the leak.
- `tools/unity.sh check`: "FFXU compile ok", exit 0; ProjectSettings.asset unchanged (`additionalCompilerArguments:
  {}`).
- Mono win64 release player built from HEAD with `FFXU_RELEASE=1`: "Succeeded (0 errors)", exit 0; 0 home/project path
  strings in all 10 FFXU.*.dll and MoonSharp.Interpreter.dll (was a full path each); the PDB path reads
  `./Library/Bee/artifacts/...`; ProjectSettings unchanged afterwards. The only file still holding a path was
  ffx_unity_core.dll, the worktree's existing dev plug-in copied in (not rebuilt by this run); package.sh rebuilds it
  through `native.sh` with the remap, which the launcher rebuild above shows works.
- No live smoke rerun: the fixes change what package.sh builds, so the right live check is on the real rebuild
  (below), not on a `--no-build` repack of leaking binaries.

## Publish

The 0.1.0 files in the main tree's `.scratch/release-package/0.1.0/` are **not** the ones to publish: they carry local
paths in the launchers, plug-ins and player assemblies. A `--no-build` rerun is not enough (the plug-ins and players
must be rebuilt with the remap/pathmap). After landing:

1. `tools/package.sh 0.1.0` (full build, clean tree, on ffxu-dev HEAD); the census must print OK with the leak check.
2. Linux single-file smoke through tools/xleft.sh (FFXU_XLEFT_DIR=/data/shared/ffxu-runs/release-package, devsave 7)
   and the Windows one under wine as the lane did.
3. Then the printed gh line.

## Follow-ups

1. Per-crate licence notice for the plug-in's Rust dependencies (cargo-about), before or with 0.2.0.
2. Launcher: refuse Windows reserved names; require an absolute `FFXU_LAUNCHER_CACHE`; Windows job object so the
   player dies with the launcher; prune never removes a build another launcher is running.
3. Census: hash files over 64 MB too, look inside Unity bundles.

Owner check: after the full `tools/package.sh 0.1.0` rebuild, download both single files on a clean machine, run each
once (first run unpacks, second starts at once), and confirm `sha256sum -c SHA256SUMS` passes for all five files.
