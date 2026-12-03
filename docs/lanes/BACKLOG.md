# Backlog: owner requests not yet assigned to a lane

The lead keeps this list. Each entry gives the owner's request, its date, and where it goes. When a lane takes an
entry, move it into that lane's brief and delete it here.

## UI polish

- **The autosave indicator becomes a running chocobo** (owner, 2026-12-03, "eventually"). Replace the autosave
  notice and label with a small, cute, chibi-style chocobo running happily. It must be FFXU's own original art: an
  animated sprite sheet or a small stylised 3D model, made by us, with nothing from the game. It should be short
  and unobtrusive, and play while the save is written. Goes to a UI-polish lane after B7, B8 and B10, or to the
  remaster art pass.

## Assigned elsewhere (kept here until landed)

- **Background volume as one line** (owner, 2026-12-03): on lane B7's Audio page, "Background volume" is a single
  row with the label, a mute speaker toggle, a 0-100% slider and its value, the mute and the slider kept in sync.
  Every volume row uses the same one-line layout. Given to the B7 reviewer (review-pc-menu).
- **The underwater battle overlay stutters at high fps** (owner, 2026-12-03): given to lane R1 (fx-remaster), as a
  cheap correct fix now. Recreating it waits for the underwater remaster.
- **Per-channel volumes** (owner, 2026-12-03): `ffxu_set_audio_volume` from the B6 reviewer
  (review-audio-movies), wired into B7's Audio page.

## Classic fidelity (before the remaster's lighting, R2)

- **Close the sweep to at least 100/110** (owner, 2026-12-03: "doing it now is better than later", before
  lighting, shadows and new effects make the picture drift on purpose). Design section 7.1, "Classic stays the
  yardstick". B2b (world-fixes) closes the missing-UV class: 5 of the 6 magenta/green saves now pass. What remains,
  for a follow-up classic-fidelity lane:
  - effects drawn brighter than the reference: 3, 4, 5, 20, 51, 53, 67, 69, 72, 91, 96, 102, 105, 108, 109. The
    source is the Main effects pass, so the lane works with R1 (fx-remaster);
  - camera and timing: 6, 22, 24, 30;
  - layer cutouts: 17, 62;
  - lighting and colour leftovers: 10, 12, 63, 66 (13.7), 81, 85;
  - save 61's fog (the worst).

  Each fix is checked on the sweep with every remaster feature off. Starts when fewer than 8 agents are running.

## Native

- **Voice stall after a movie's natural end, under load** (found by the B6 review, 2026-12-03). After Luca's movie
  plays to its end (not skipped), the script's first voice line (`iVoiceRead`, FMOD command 0x10) is pushed, but
  the FMOD manager never reads the voice bank, so the script waits forever while the game keeps updating. It
  reproduces with two players running at once (2 of 2), and appeared at random under heavy load before. Skips
  never stall. Write-up: `docs/lanes/known-issues/movie-natural-end-voice-stall.md` (it lands with B6's fixes).
  Suspects: ffx-host's FMOD turn on the real clock, our `Fmod_PushCommand` wrapper, the movie stream mixed past its
  PCM. Needs a native lane with tracing in the FMOD manager thread. A fault in upstream is written up in
  `docs/upstream/` for the owner to decide on. Next native lane, once fewer than 8 agents are running.

## Design

- **A full UI design pass** (owner, 2026-12-03): today's menus, subtitles, HUD and screens are functional first
  versions; "we'll definitely need to redo them at some point later". One visual language across the welcome,
  the Esc menu, the field menu, messages and subtitles, the battle UI, saves, the map and the overlays: type,
  colour, motion, sound and controller focus. Starts after the functional lanes (B7, B8, B10, B12, B13, B14) land,
  as its own lane with a written design and mock-ups for the owner first. Lane B11's safe area is its frame.
