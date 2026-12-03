# Backlog: owner requests not yet assigned to a lane

The lead keeps this list. Each entry gives the owner's request, its date, and where it goes. When a lane takes an
entry, move it into that lane's brief and delete it here.

## UI polish

- **The autosave indicator becomes a running chocobo** (owner, 2026-12-03, "eventually"). Replace the autosave
  notice and label with a small, cute, chibi-style chocobo running happily. It must be FFXU's own original art: an
  animated sprite sheet or a small stylised 3D model, made by us, with nothing from the game. It should be short
  and unobtrusive, and play while the save is written. Goes to a UI-polish lane after B7, B8 and B10, or to the
  remaster art pass.
- **Log unsupported game-text pen arguments once each** (B13's review, 2026-12-04). `MessageView.Clean` drops
  `{07:xx}` codes it doesn't support without saying so. Log each unsupported argument once, as it already does for
  other unhandled codes. The reviewer left draft tests for this, plus a warm-capture allocation check for
  `message_text`, in `.scratch/followups/text-vars-pen-args-and-alloc-tests.patch` (not applied: the logging isn't
  written yet). Small; it goes to the next lane that touches `MessageView`.
- **One list of self-ending flags** (B6's review, 2026-12-04). The flags that make a run end itself are listed three
  times: `Boot.SelfEndingFlags`, `FpsHud.AutomationPrefixes` and `GameHost.IsToolRun`. Have `FpsHud` and `GameHost`
  call `Boot.IsSelfEnding`. Small; it goes to the next lane that touches `Boot` or `FpsHud`.

## Assigned elsewhere (kept here until landed)

- **Voice stall after a movie's natural end, under load** (B6's review, 2026-12-03): lane N2 (voice-stall),
  2026-12-04. Brief: `docs/lanes/briefs/N2-voice-stall.md`.
- **Background volume as one line** (owner, 2026-12-03): on lane B7's Audio page, "Background volume" is a single
  row with the label, a mute speaker toggle, a 0-100% slider and its value, the mute and the slider kept in sync.
  Every volume row uses the same one-line layout. Given to the B7 reviewer (review-pc-menu).
- **The underwater battle overlay stutters at high fps** (owner, 2026-12-03): given to lane R1 (fx-remaster), as a
  cheap correct fix now. Recreating it waits for the underwater remaster.
- **Per-channel volumes** (owner, 2026-12-03): `ffxu_set_audio_volume` from the B6 reviewer
  (review-audio-movies), wired into B7's Audio page.
- **Close the sweep to at least 100/110** (owner, 2026-12-03): lane B15 (classic-fidelity), 2026-12-04.

## Remaster look

- **Switch between the original and new graphics while playing** (owner, 2026-12-04: "some remakes have a toggle
  where you can switch between old and new graphics. That would be cool for us to do, too, and it would allow you
  to preserve a vanilla look for comparison to the baselines").
  - **One key, live, and in the menu.** It flips the whole picture between Classic and Remastered at once:
    materials, lighting, post, effect replacements (R1's footprints and pyreflies) and, later, upscaled textures.
    It's also a setting in B7's Graphics page. Design section 7 already plans F7, as in gd-ffx.
  - **No pause, hitch or reload on the switch.** Both paths stay resident, the game keeps running, and the frame
    after the press is already the other look. A short cross-fade is optional.
  - **Classic is a whole-game state, not a set of individual switches.** `--look=classic` and the in-game Classic
    both draw exactly what the sweep measures, so a player's Classic picture is the baseline picture. That needs
    one shared "Look" state that every remaster feature reads, replacing today's start-up-only `--look=classic`
    (`GameSettings.ForceClassic`). The sweep keeps forcing it and checking that it holds.
  - **A side-by-side or wipe view** (dev menu first) helps the comparison: split the screen at a draggable line.
  - **Done when:**
    - the switch is instant on the real GPU (no frame over 16 ms at the press);
    - a sweep save shot with the live toggle set to Classic matches one shot with `--look=classic` within the
      run's own noise.

  Goes to the Remastered-look lane (R2), or sooner as a small lane once R1 lands, since R1's footprints are the first
  remaster feature that needs it.
- **Upscaling and anti-aliasing that work** (from B7's review, 2026-12-04). B7 hid its Upscaling and
  Anti-aliasing rows because neither worked: StateView3D turns camera post-processing off, which URP's FXAA, SMAA,
  TAA, FSR and STP all need. Make them real in the Remastered look (R2), with proof that the Classic picture at
  scale 1.0 with AA off is unchanged (one sweep save under 0.5/255), then show the rows again.

- **Caustic glass behind the Esc menu** (owner, 2026-12-04): a reusable caustics source and a blur-from-mask pass,
  first as the Esc menu's moving water-glass backdrop, with a dev-only Developer page (polarity and the look's
  values). Brief: `briefs/R3-caustic-glass.md`. Next lane when fewer than 8 agents are running; the menu wiring
  waits for B7 to land.

## Design

- **A full UI design pass** (owner, 2026-12-03): today's menus, subtitles, HUD and screens are functional first
  versions; "we'll definitely need to redo them at some point later". One visual language across the welcome,
  the Esc menu, the field menu, messages and subtitles, the battle UI, saves, the map and the overlays: type,
  colour, motion, sound and controller focus. Starts after the functional lanes (B7, B8, B10, B12, B13, B14) land,
  as its own lane with a written design and mock-ups for the owner first. Lane B11's safe area is its frame.
