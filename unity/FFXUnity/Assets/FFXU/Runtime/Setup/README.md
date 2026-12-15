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
folder). Run players on the test box (`tools/test-box.sh (not published) run`), not on the machine the agents work on.

- `--selftest-firstrun`: welcome, found, check, choices, loading, the game's notice. Run it a
  second time on the same data folder for the returning path (it logs
  `returning player; loading the saved folder`).
- `--selftest-firstrun=bad --game-dir=DIR` (a folder without the game): the picker and the
  missing-file message.
- `--selftest-firstrun=missing-runtime` (a fixture without `msvcr110.dll`) and
  `--selftest-firstrun=boot-error` (the folder vanishing after the check).
  A failed start shows a short reason (`GameStoppedRules.ShortReason`); the full error follows it in the
  scrolling body, and the footer buttons never shrink (lane B266). "Choose game folder" takes the focus, so
  keyboard and pad reach it at once. The boot-error test checks that after layout (button focused, inside the card,
  card inside the window); `--firstrun-boot-error-chain` stands a long made-up caller chain in for the error and
  checks the short copy line and the full chain in the body, and `--firstrun-shot-dir=DIR` keeps a picture.
- `--selftest-firstrun=shots --firstrun-shot-dir=DIR [--firstrun-browse=FOLDER]`: walks the
  screens without choosing and saves a picture of each (found, find your game, the browser in
  FOLDER and in its parent, prepare, prepare with focus). With `--firstrun-shot-dir` the other
  modes also save the loading screen.

## The sea

The welcome's sea is `Resources/SetupSea.shader` on its own clock (`_SeaTime`, from 0 when it first
draws). Until then the welcome shows a baked still, the same shader at time 0: `SetupSeaStill`
(640x360, 16:9) or `SetupSeaStillWide` (840x360, 21:9), whichever aspect is nearer the window's,
cropped to it (never stretched). Once the live sea has drawn, the still fades out over 0.3 s. The
stills import uncompressed, without mipmaps or a power-of-two rescale, clamped.

Regenerate them after changing the shader: FFXU › Generate setup sea stills in an editor with
graphics, or the player with `--no-game --setup-sea-stills=DIR` on the test box (copy the two PNGs
into `Resources/`). The player run also checks each baked still against a fresh render at time 0
and logs the difference (0/255 on test-box's Radeon). `--firstrun-sea-check`, with a first-run
self-test, logs the welcome's sea frame by frame through the fade (16:9 on test-box: at most 0.75/255
on average between frames).

## Preparing the next area (the loading screen)

`LoadingScreen` hosts `LoadingView` on its own panel (sort order 70: above the game's UI, below the
welcome). It comes up when the game's area is not drawn yet (the next map imports) and the wait has
passed half a second, so a quick room change never shows it; it fades in and out over a quarter
second. It is FFXU's own screen: the Classic look does not change it, it never covers a movie, the
welcome, or the battle results screen (or its closing fade), and returning from a battle arena back
to the same field room starts a wait only after half a second uncovered (`LoadingWaitRule.ReturnGrace`,
lane B106), so a restore that runs on shows the screen, not a frozen battle frame. Automated runs never show
it (self-tests, benches, the sweep, any `--devsave` run and the other checks' pictures:
`LoadingScreen.IsAutomated`). While it shows it holds the input, so Escape opens no PC menu behind it.

- **The files.** In progress first, then the queue in the order it will be read, at the normal size;
  below, smaller and grey, the ones done this wait, newest first; each group ends with "and N more".
  The rows come from the native importer's ring (`FfxGame.ClassicRecentJson`, models and maps) and the
  library's own `LoadLog` (Unity's read of a model and each texture it decodes, most of a first visit).
  A wait holds what was unfinished when it began and everything asked since (`WaitScope`), and
  "newest" is across both sources (`LoadingWait`). The rows have fixed heights so that 8 loading and
  12 done rows, with both "more" lines, fit the list's box at any aspect.
- **The showcase.** A model that is already resident turns once every 24 s, left of centre, drawn at
  random from three pools (`ShowcasePicker`, lane B414) and never the model shown just before: the
  weapons and objects seen in the latest rooms (`ShowcaseMemory`; a weapon is named in the game's
  text when a party member holds it), the aeons `AeonModelCache` has staged that no preview is
  borrowing (borrowed for the screen, returned the moment it hides; a busy aeon is skipped, never
  stolen), and the party members `PartyModelCache` has staged, the same way (the borrow/return rules
  are the aeons'; a busy party member is skipped, never stolen). Only aeons and party members the
  save has met (`PartyMember.Joined`) are drawn, so the screen never spoils one; when the only
  model held is the one just shown, it is shown again rather than nothing. It never starts an import or an
  archive read: an aeon or a party member plays its cache's battle idle; otherwise the model rests
  in its bind pose. The pose starts at a random frame of the loop and blends between frames by real
  time as it plays, so there are no 30 Hz pose steps. Aeons are framed with their cache's square
  camera (`EnemyModelPreview.CameraFrame` — Bahamut and Anima are big); gear and party keep the
  studio turn. It is drawn as the battle portraits are (its own materials, a studio light, no room
  fog) into a texture, at most 30 times a second, with no allocation per frame. Nothing held yet:
  the list alone.

- **The party model cache** (`PartyModelCache`, lane B414 part 1). The seven playable party members'
  chr models (c001 Tidus through c007 Rikku) preload once in the background after the aeons' preload
  is done (one preload at a time), through the same machinery as the aeons' cache
  (`ResidentModelCache`: the queue, the yield rules, the incremental framing, the borrow/return, the
  metrics). The imports stay resident for the session, so the party picker's and the menu model
  views' `library.Load("chr", ...)` calls complete on the spot and their first open no longer waits
  on a load; the staged, framed instances are also the loading showcase's party pool. Entries nobody
  borrows sit disabled with zero per-frame work. It holds about 65 MB; on a machine with less than 8
  GB of system memory it stays off (logged once). `--no-party-preload` turns the preload off (the
  aeons' is `--no-aeon-preload`).

`--no-loading-screen` turns it off; `--no-showcase` keeps the list alone.

`--loading-check=DIR --devsave=7 --loading-next=10` (a cold `--data-dir` under `.scratch`, the game
folder explicit) is its check: from developer save 7 it loads save 10 (a room not visited: the
screen, its list and a showcase), then 7 again (the parked room: a quick change, no screen), then
10 again (a revisit). It saves pictures in DIR (the list early and at its tallest, the showcase, the
quick change), fails if the list runs past its box, logs each wait, and ends with
`ffx loading: PASS` or `FAIL`. With
`--no-showcase` or `--no-loading-screen` it times the same waits for comparison.

`--loading-extra=SAVE,SAVE...` (lane B414) adds more devsave swaps to the check (the first two saves,
then the extras alternating with the first) until it has shown at least 6 loading screens and
pictured one model of each pool. Give extras whose developer saves sit in different rooms: a room
already imported reloads in well under a second, and a load that quick never shows a screen at all —
only first visits to fresh rooms hold the screen long enough to count. Each screen logs
`ffx loading: showcase screen N: model M pool=P clip=C frame=F pools g=G a=A p=P` (P is `gear`,
`aeons` or `party`, C the clip's motion id or `rest`, F the pose's random start in its loop, and
G/A/P how many models each pool had at the draw: an empty pool is evidence, not a guess), and a new
pool's first picture is saved as `6-showcase-P-M.png`. A pool that nothing resident fed is logged as
missing, not failed. Each screen's hide also logs the showcase's main-thread render cost
(`ffx showcase render: N draw(s) of M, main-thread mean/max ms`).

`--selftest-results-load-flash --devsave=7 --battle=6,0,0 --language=en --assume-focus` (lane B106,
`ResultsLoadFlashTest.cs`) enables the loading screen on a developer-save run, fights
`--rlf-battles=N` battles across `--rlf-speeds=1,4` and `--rlf-always1x=on|off|both` (or flees with
`--rlf-mode=flee`), writes a per-frame CSV (`--rlf-log=FILE`), optionally records a 60 fps clip of
battle #1 (`--rlf-clip=DIR`), and fails if the loading screen shows on any battle-end frame. With
`--rlf-mode=room --rlf-room-jump=MAP` (cold `--fresh`) it verifies a real room change still shows
the loading screen.

On test-box's Radeon (2026-12-04): the first visit to `bsil06` takes 3.75 s with the showcase, 3.79 s
with the list alone and 3.66 s with no screen (three runs each; the game's own reads take 2.2 s of
it); the change back takes 0.1 s with no screen. The welcome's first frame is at 0.44-0.48 s (0.58-0.70 s
with other players on the box). Over its first 3 s (the panel built, the game found, the card fading
in) it runs at 93-108 fps with Vulkan and 90-100 with OpenGL; at rest it holds the 160 fps frame cap
with either, with or without the live sea (`--no-setup-sea`, timing only, leaves the still).
