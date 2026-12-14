# B329 airship-list-language: the airship screen shows Japanese instead of English (URGENT)

Owner bug report 2026-12-14 14:50 (build 173), marked urgent: "uhh the airship destination list is in japanese
instead of english."
- Place: map 382 `hiku21` (Airship · Bridge, the NavMap), event `hi/hiku2100`, story 2915, previous map 194.
  Remastered look, game speed 2×, window 3440×1440, text language "the game's default", snapshot `Language: 1`.
- The report, without its save, is in the main tree at
  `.scratch/owner-2026-12-14-d/reports/2026-12-14_1450_hiku21/` (`report.md`, `screenshot.png`, `snapshot.txt`,
  `player-log-tail.txt`). Read it from there; don't copy it into git. You may look at the screenshot.
- In the screenshot, the game's own help line is English ("List: Select airship destination list.") but the three
  buttons read リスト / インプット / サーチ (List / Input / Search) and the bottom bar shows garbled glyphs. So the
  game's text is English, while the pictures that hold words are drawn from the Japanese set.

## What we know

- The NavMap is the game's own 2D screen, drawn by FFXU's 2D room layers (`Runtime/MapLayers.cs`, the 2D layer
  shaders, "UI prerender overlay"; `docs/rooms-3d-census.md` lists `hiku21` as an overlay room with 48 layers).
  B291 (`.scratch/landed/capture-helper/REPORT.md`, "Airship counter") found that the list rows are map-part image
  frames (parts 11..25) set by the event script (`MapPartSetFrame`). The words are pictures, not text.
- The player log shows the room's textures loading from `PS3Data/map/hiku/hiku21/fp/tex/D3D11/*.dds.phyre` and
  `PS3Data/event/obj/hi/hiku2100/tex/`. Find where the game keeps the English versions: a language folder, a
  language suffix, other texture ids picked by language, or a different part/frame number chosen by the script.
  Use the game's data (read-only), our import tools and `upstream/ffx-rust`.
- Native code already has language codes (`"us"` in `classic.rs`, `abi/name_entry.rs`, `ffx_text::Language`).

## Do

1. **Find the cause.** Show exactly why FFXU draws the Japanese pictures: which file or frame it loads, and which one
   the game picks for English (and how the game decides). Check Classic and Remastered.
2. **Fix the class, not the instance.** Every picture with words that the game localises must follow the language
   setting, not only this screen: other 2D rooms and overlays, event objects (`event/obj/.../tex`), menus drawn from
   map parts, battle or minigame screens that use the same loader. Run a census over the rooms and event objects
   our tooling can reach: list each one with a language-specific texture, and check FFXU now picks the right one.
   If the text language setting is "the game's default", use what the game itself uses.
3. Both looks; other languages (at least Japanese and one more) still pick their own pictures.

## Tests

- An EditMode test (and a native test if you touch native code) for the language rule: fails before, passes after.
- Live on x-left from your own build: the airship destination list in English in both looks, with pictures in
  `.scratch/airship-list-language/`. B291 could not open the List with scripted input: find a way (the event's own
  path, a developer save at the airship, `--warp`/room-warp to 382 with the right story, or a tap the game accepts)
  and say which one you used. If no developer save reaches the airship, say so at once in STATE.md: the lead may get
  the owner's permission to use their save.
- A second room from your census, live, in English.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode` with the filters for what you touch (e.g.
  `"MapLayers|ClassicLayer|Language|Texture|RoomGraph"`). Native checks too if you touch native code
  (`tools/native.sh clippy`, `tools/native.sh test linux`, `tools/native.sh build linux`,
  `tools/native.sh install-unity`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-list-language tools/xleft.sh --host x-left sweep 7 15 27` stays
  exact.

## Report

Write `.scratch/airship-list-language/REPORT.md`:
- line 1: `ready <sha>` or `blocked <sha>`;
- the cause, the fix and the census (what you checked, what was wrong);
- pictures (paths), tests, sweep and follow-ups;
- an owner-check line ("try in build NNN: …").

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/airship-list-language`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and
    `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-list-language`.
  - Developer saves only; never the owner's `last-save/`, never `.scratch/owner-*` saves, never `~/.config/unity3d/`.
  - `--exclusive` at most 300 s, windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git: no screenshots, textures, dumps or clips. `upstream/`, ffx-rust, Steam
  and the game folder are read-only.
- **Processes:**
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it.
- **Before each commit:**
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Commit each working step. If `ffxu-dev` moves, merge it (keep both sides).
