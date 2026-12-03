# First-run setup

Launch FFX Unity without options. It looks for the game in this order: `--game-dir`, `FFX_GAME_DIR`,
the folder chosen last time (`setup.json`), then Steam (the registry on Windows; `~/.steam/steam`,
`~/.steam/root`, `~/.local/share/Steam`, Flatpak and Snap on Linux; every library in
`libraryfolders.vdf`; `appmanifest_359870.acf`'s `installdir`). It only reads Steam's records.
Libraries and copies are compared by resolved path, so symlinked Steam roots list each once; a
library path that cannot be read is skipped. A folder is a game folder when it has `FFX.exe` and
`data/FFX_Data.vbf` (and `msvcr110.dll`, which the core opens at start).

The screens:

- **Game found.** Each copy that checks out, as a row: its source (Steam, Command line,
  Environment, Chosen last time), its full path wrapped at folder boundaries, and the action.
- **Find your game.** First what was found: each copy ("Use this copy") and every Steam
  library, even one without the game ("Browse" opens the browser there). Then the browser:
  breadcrumbs (root, "…", the last three folders), the typed or pasted path with completions,
  the subfolder list, quick places (home, the drives or real mounts, the Steam libraries) and a
  live check of the folder in view. The footer always shows the check and
  **Use ‘<folder>’** with its full path; it is enabled only when the folder checks out. On
  Windows the system folder picker is offered as well.
- **Prepare the game.** FFX Unity builds its own copies of the game's models, textures and
  sounds from the install and never changes it. The game folder is shown as a row with
  **Change**. Two options: **As needed** (about 128 MiB now, the rest while playing; the
  default) or **Everything now** (up to 9.7 GiB, about 5 minutes; offered only with enough
  free space). Then the text and voice language, and **Copy my Steam saves** when a save
  folder is found (copied in, never written back, never replacing an FFX Unity save).
- **Loading**, with the named step and real progress, then the game's own opening in the same
  process.

Mouse, touch, keyboard (Tab, arrows, Enter) and pad all work; Esc or the pad's B/East goes back
a screen. Every focusable control shows a gold focus border.

A returning start (the saved folder still checks out) goes straight to loading. It keeps the
language the game's settings hold; only a choice on "Prepare the game" writes it. If the folder
has gone, the welcome shows again with the reason. Changing the folder from the menu
(`SetupFlow.RequestChangeFolder()`, called by the PC menu's Game page) saves the choice for the
next start; the running game is not touched.

## Self-tests

Every self-test needs `--data-dir=` under a `.scratch` folder (it refuses the default data
folder) and runs with `FFX_NO_STEAM=1`. Automated runs never search the real Steam roots or save
folders: give them `FFXU_STEAM_ROOT` (a fake Steam root whose library links to the game's files
with symlinks; never write into the game folder) and `FFXU_STEAM_SAVES_DIR` (a synthetic save
folder). Run players through `tools/headless-env.sh` under `tools/capped.sh`.

- `--selftest-firstrun`: welcome, found, check, choices, loading, the game's notice. Run it a
  second time on the same data folder for the returning path (it logs
  `returning player; loading the saved folder`).
- `--selftest-firstrun=bad --game-dir=DIR` (a folder without the game): the picker and the
  missing-file message.
- `--selftest-firstrun=missing-runtime` (a fixture without `msvcr110.dll`) and
  `--selftest-firstrun=boot-error` (the folder vanishing after the check).
- `--selftest-firstrun=shots --firstrun-shot-dir=DIR [--firstrun-browse=FOLDER]`: walks the
  screens without choosing and saves a picture of each (found, find your game, the browser in
  FOLDER and in its parent, prepare, prepare with focus). With `--firstrun-shot-dir` the other
  modes also save the loading screen.
