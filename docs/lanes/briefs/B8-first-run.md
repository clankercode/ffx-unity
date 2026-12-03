# Lane B8 `first-run`: greet the player, find the game, load with progress

Read, in order: `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree),
`docs/superpowers/specs/2026-12-03-ffx-unity-design.md` (sections 2a, 4.3, 5, 8, 12), `REQUIREMENTS.md`
(answers 10 and 11), `tools/find-game.sh`, `unity/FFXUnity/Assets/FFXU/Runtime/GameHost.cs`, `Paths.cs`,
`Boot.cs`, `GameSettings.cs`, `Runtime/UI/Ui.cs` and `ffxu.uss`, `native/ffxu-cli/src/main.rs` (`doctor`), and
`native/ffx-unity-core/src/abi/classic.rs`. Write in English.

## Why

The owner, 2026-12-03: a bare start of the program should not show the placeholder scene. Today, with no
`--game-dir` and no `FFX_GAME_DIR`, `GameHost` returns early and you see Boot's scaffold geometry. The owner wants
a pleasant, FFX-themed welcome that guides the player through setup:
- find their Steam copy automatically, or let them pick the folder;
- then carry on loading in the same process (preferred over restarting);
- show progress indicators for anything that isn't near-instant.

## Goal

Start the program with no arguments and get a calm, polished welcome. Within a few seconds it has found the game,
or it guides you to pick the folder. It checks the folder, explains any problem in plain words, and then goes
straight into the game's own opening in the same process, with real progress shown for whatever loading it
needs. On later starts it skips the welcome and goes straight to loading. Nothing of the game is shipped: before
the game is found, every picture and sound is FFXU's own.

## Scope

1. **Finding the game (C#, `Runtime/Setup/`).** Search in this order:
   - `--game-dir`;
   - `FFX_GAME_DIR`;
   - the saved choice;
   - Steam.

   For Steam:
   - Find the Steam root. On Windows: registry `HKCU\Software\Valve\Steam\SteamPath`, then
     `HKLM\SOFTWARE\WOW6432Node\Valve\Steam\InstallPath`. On Linux: `~/.steam/steam`, `~/.steam/root`,
     `~/.local/share/Steam`, the Flatpak and Snap paths, built from `HOME`. Never write a path into tracked files.
   - Read every library in `steamapps/libraryfolders.vdf` (a small VDF reader with unit tests).
   - Read `appmanifest_359870.acf`'s `installdir`.

   A folder is accepted when it has `FFX.exe` and `data/FFX_Data.vbf`. All searching runs off the main thread and
   only reads. Report every candidate found, not just the first.
2. **Checking it (native, `ffxu_game_check`).**
   - The checks are `ffxu doctor`'s:
     - the archive opens;
     - `FFX.exe` is the build the core supports (its SHA-256);
     - the cache folder's free space against the on-demand estimate and the full import's measured 9.7 GiB.
   - Return JSON. Report progress for the hash.
   - Put it in a new ABI file (`abi/setup.rs`), with a header block, the C# wrapper and a line in `Interop/README.md`.
   - Every failure gets a plain message saying what to do: "This copy of FFX.exe is a different version. In Steam,
     choose Verify integrity of game files." / "data/FFX_Data.vbf is missing." / "Not enough free space for the
     cache: N GB needed, M GB free on <drive>."
3. **Picking a folder.** If nothing is found, or the player wants another copy:
   - an in-UI folder browser in UI Toolkit (drives and places, folders, back, typing or pasting a path), working
     with mouse, touch, keyboard and pad, which checks each folder live and says which file is missing;
   - the system folder dialog where it's cheap to offer: on Windows, `IFileOpenDialog` through COM P/Invoke; on
     Linux, the XDG desktop portal (through `gdbus` if present), else hidden.
4. **Continuing in the same process.**
   - Once checked, the folder is saved to `Paths.Data/setup.json`, together with the cache format version and the
     language chosen.
   - `GameHost` starts the game from there (a late `Start(dir)`, no restart): `Paths.Game` gains the saved choice.
   - Hand over to the game's own opening (lane B4's notice and title), with no flash of the placeholder scene.
   - Only Boot's no-game batch check (`-batchmode -quit`) may still show the scaffold. Keep it there.
   - Lane B4 (`game-ui`) is changing `Boot.cs` and the opening right now: merge `ffxu-dev` once it lands, then make
     your change on top. Agree the handover with B4 through the lead.
5. **A few first-run choices** (keep it short, with defaults ready to accept):
   - **Text and voice language:** the game's `GameSetting.ini` in FFXU's sandbox, through `GameSettings.SetGameLanguage`.
   - **Importing:** "on demand" (the default) or "everything now", with the measured size and time, and the free
     space.
   - **Saves:** "import my Steam saves" (the owner's answer 11: copy them in, never write back). Show it only when
     the save folder is found, and make it skippable; it is also offered later from the menu. Your tests must never
     read the machine owner's real saves (RULES.md rule 2): use a synthetic save folder through an override
     variable (`FFXU_STEAM_SAVES_DIR`).
6. **Loading, with progress.** Anything that isn't near-instant shows real progress:
   - the hash;
   - opening the archive and the classic library;
   - the first map's import;
   - "everything now".

   Progress is determinate where the work is countable (files, bytes) and a named step list otherwise. Show the
   step, the count and the time left once it can be estimated. If native counters are missing, add a progress call
   (`ffxu_classic_progress`: requests queued and done, bytes written) in your own ABI file, with the counters in
   classic.rs kept small. Lanes N1 and B6 have touched classic.rs: merge `ffxu-dev` first.

   During play, a map that is still importing shows a small, unobtrusive indicator rather than a frozen picture.
   Loading never blocks the main thread: the welcome screen stays smooth.
7. **Look.** Pleasant, calm and FFX-themed, but entirely FFXU's own art:
   - a dusk sea horizon in URP, slow water and drifting light motes;
   - FFXU's type (`ffxu.uss`), with transitions of at most 200 ms;
   - 16:9 to 21:9, and 720p to 4K.

   No pictures, music, logos or fonts taken from the game may ship. Once the folder is checked you may use the
   player's own copy at run time (for example the game's title music during the import), read through the core,
   never copied into the build. Use the `visual-review-and-fix` skill on the screenshots and fix until both its
   reviews pass.
8. **Returning players.** If the saved folder still checks out, go straight to loading, showing progress only
   where it's needed. If it has gone, show the welcome again with the reason. "Change game folder" lives in the menu
   (lane B7's settings, Game page). Agree that entry point with B7 through the lead.

## Checks

- **EditMode tests:**
  - the VDF and ACF readers (synthetic text, Windows and Linux path forms, escaped backslashes);
  - the search order;
  - `setup.json` load and save;
  - the free-space maths.
- **Native tests** for `ffxu_game_check`: a missing file, a wrong build (a synthetic `FFX.exe`), with the game
  present, and without it.
- `--selftest-firstrun`, using a fake Steam root (`FFXU_STEAM_ROOT`) whose library links to the real game's two
  files. Use symlinks, and never write into the game folder. It drives the whole flow:
  - welcome;
  - found;
  - check passes;
  - choices accepted;
  - loading with progress;
  - the game's notice reached in the same process.

  A second run with a bad folder must show the picker and the missing-file message.
- A bare start, `FFXUnity.x86_64` with no arguments and no variables, run under Xvfb with an isolated data folder
  (`FFXU_DATA_DIR`), reaches the welcome and finds the game through the fake Steam root. Take screenshots of each
  step into `.scratch/b8/`.
- **Timing, on the real GPU through the isolation skill (`$FFXU_GUI_ISOLATION`):**
  - the welcome's frame rate;
  - time from start to the welcome's first frame;
  - time from accepting to the game's notice, with the cache warm and with it cold.
- Linux and Windows builds. The privacy check passes. Nothing of the game in git.

## Files

You own the new `Runtime/Setup/` folder (or `Runtime/UI/Setup/`), the new native ABI file, and its header block. You
may make small, named changes to `GameHost.cs` (the late start), `Paths.cs` (the saved choice), `Boot.cs` (after
B4 lands), and `ffxu-cli` (sharing `doctor`'s checks with `ffxu_game_check`: move them into a function both use).
Report problems you find in other lanes' files instead of fixing them there.

Commit in your worktree, `lane(first-run): ...`. When a slice is green, ask the lead to land it. Report at most 400
words: what was built, the measured times, and what is known not to work.

## The owner's feedback on the first version (2026-12-03)

A follow-up slice, after the review's fixes. The owner: "a good start", but:

1. **"Make it yours"** is worded strangely and doesn't say what the choice is. The screen is about preparing the
   game's assets, so say that:
   - Title: "Prepare the game".
   - One line: FFX Unity builds its own copies of the game's models, textures and sounds from your install, and
     never changes the install.
   - The import choice is two clear options (radio buttons or a segmented control, not a toggle):
     - "As needed": a fast start, about 128 MiB now;
     - "Everything now": up to 9.7 GiB, about 5 minutes.

     Each option states its size and time, and the free space is shown beside them.
   - Language and the Steam-saves copy stay on this screen.
2. **Say which folder.** This screen shows the chosen game folder as its own row: the source (Steam, the command
   line, or the one you picked last time), the full path (wrapped or middle-ellipsised, with the full path on hover
   or focus), and a "Change" action on that row. Never a bare "Change folder" with no folder shown.
3. **"Find your game" starts with what was found.** Every detected game copy, and every Steam library even where no
   copy was found, is a quick link at the top of the screen:
   - a copy: its path and "Use this copy";
   - a library: a row that opens the browser there.

   The manual path entry and the browser come below them.
4. **A better folder browser.** Replace the text field and "Parent folder" buttons with a real in-app browser:
   - a breadcrumb path, with the typed path kept and completing as you type;
   - a list of subfolders, navigable with keyboard, mouse, touch and pad;
   - quick places: the Steam libraries, drives or mounts, home;
   - live validation of the folder in view: a check mark when `FFX.exe` and `data/FFX_Data.vbf` are there, and
     otherwise what's missing.

   The system picker stays as an extra where it works.
5. **The "Use this folder" button names its folder**, for example "Use ‘FINAL FANTASY FFX&FFX-2 HD Remaster’", and
   the full path is visible next to it. It's enabled only when the folder in view checks out.

Checks: screenshots of each changed screen in `.scratch/b8/`, at 16:9 and 21:9, with a long path. The
`visual-review-and-fix` skill until both of its reviews pass. The self-tests still pass.

## Part 2: the loading screens (the owner, 2026-12-04)

> "when preparing next area shows up, it should show the list of files that are being loaded. also show all the
> loaded files but in smaller font and gray."
>
> "for the loading screens like that, let's have a skyrim style loading screen where an object/weapon/armor
> (ideally one already loaded in memory) is shown slowly rotating with a dark bg."

This covers "Preparing the next area…" (`SetupFlow.cs`, today one line with a file count) and the first-run
loading screen.

1. **The files.**
   - **Loading now:** the files being imported, in the normal text size: their kind (map, character, weapon,
     motion, texture) and their game path, for example `map/bsil/bsil02`.
   - **Loaded:** the files already done this wait, below, smaller and in grey, newest first.
   - **Native side:** the importer needs a small addition. A bounded ring of recent names with their state (asked,
     running, done, failed), read through one new call, such as `ffxu_classic_recent(buf)` returning
     `{kind, name, state}` rows. Add it in its own `abi/` file. The importer is `native/ffx-unity-core/src/classic.rs`
     (`request`, `progress`); don't change `ffxu_abi_version`.
   - **Scale:** the list must stay readable with hundreds of files. Show the newest of each group that fit, and
     an "and N more" line.
2. **A Skyrim-style showcase while it loads.**
   - **The scene:** a dark background, a soft key light, and one model turning slowly (about one turn every
     20-30 s) in the middle of the screen, slightly off-centre, leaving room for the text.
   - **The model:** a weapon, armour or object, ideally one already in memory, such as a party member's weapon
     (`chr/wep/...`), which the game loads with the party. Choose from what `ClassicLibrary` already holds, so the
     showcase never adds to the load it's waiting for. If nothing suitable is loaded yet (the very first load),
     show the dark background and the list alone.
   - **Its name:** the model's name in the game's own text when there is one, such as a weapon's name.
   - **Transitions:** a gentle fade in and out. On a fast load (under about 0.5 s) show nothing, so a quick room
     change never flashes the screen.
   - **Classic look:** this screen is FFXU's own, so the Classic look doesn't change it. It must not draw during a
     sweep capture.
3. **Cost:** the showcase must not slow the load. It renders at most 30 fps while loading, with no allocation per
   frame.

**Checks:**
- pictures at 16:9 and 21:9 of:
  - a first visit to a map with a long file list;
  - a quick room change, with no flash;
  - a showcase with a weapon;
- the load time with and without the showcase (equal within noise);
- the `visual-review-and-fix` skill until both of its reviews pass.

Part 2 starts after Part 1 lands.
