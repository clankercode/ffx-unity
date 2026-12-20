# B575 audit-small-fixes: Monster Arena key hints, "|||" in a tutorial box, flee the Magic Urn, airship music

From the 2026-12-20 report audit (`.scratch/report-audit-2026-12-20/AUDIT.md`): four owner reports that no lane took.
Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-20z/reports/2026-12-17_1429_nagi07/` (Calm Lands · Arena, build 228, a game menu, ×2):
   "formatting on this menu got a bit f'd up". Screenshot: our Monster Arena "Select area." window; the key-hint
   block at the bottom left is squeezed to one or two letters a line ("Se / lec / t: / ← ↑ ↓ → / Co / nfi / rm / :
   C / Ex / it: X") under a wide empty footer.
2. `.scratch/owner-2026-12-17e/reports/2026-12-17_2014_bika00/` (Bikanel oasis, build 231): "The ||| after 'way of
   the gatekeepers' in the text box... idk if they are meant to be rendered." Screenshot: the tutorial box title reads
   "Way of the Gatekeepers III": decide from the game's text whether that is the Roman numeral III (part three of the
   cactuar tips; then it is right and only the font made it look like bars) or a control code drawn as text.
3. `.scratch/owner-2026-12-18h/reports/2026-12-18_1345_nagi05_a/` (Cavern of the Stolen Fayth, build 246): "with
   magic urn, we should just run from it in default profile."
4. `.scratch/owner-2026-12-16i/reports/2026-12-16_1935_hiku08/` (airship, build 214): "The airship has no music for me
   anymore. I thought it did have bg music though, so not sure where it's gone." Release READMEs 217-270 list it as
   "still queued".

## What is known

- Arena: B289 arena-ui made the screen; `Runtime/UI/Arena/ArenaPage.cs` (footer hint ~557, the grid ~146). The
  squeeze looks like a hint row given a tiny fixed width (or a flex-shrink) beside an empty element. Other screens
  share key-hint code (`KeyHint`/hint rows in `Runtime/UI/`, B403/B465 key badges).
- Tutorial text: B29 message-text, B492 message-mark-nits, B403 game-text-key-icons own the text drawing.
- Smart Autobattle: `StreamingAssets/mods/smart-autobattle/` (profiles `default.txt` etc., `lib/rules.lua`); B432,
  B464, B523, B544. There is no flee action today. Urn fights are formations `nagi05_06` and `nagi05_50` (B516
  `docs/lanes/briefs/B516-magic-urn-helper.md`; B522 urn-helper-2). The urn helper mod marks the right urn.
- Music: B24 audio-buses, B356 esc-music, B470 audio-volumes, B517 soundtrack toggle; airship rooms are `hiku*`.
  Nothing has looked at why the airship plays no music.

## Do

1. **Arena hints:** find why the hint block gets a sliver of width and fix it in the shared layout rule (a hint row
   never shrinks below its text; it wraps by whole hints, not letters). Census every FFXU screen with a key-hint row at
   UI scale 85%/100%/125%, 16:9 and 21:9; list the ones that were squeezed.
2. **"|||":** read the game's text for that box (the text tools, not a picture). If it is "III", leave the text; if
   the font draws Roman numerals as bars, say so and fix only if a better glyph exists in the game's font. If it is a
   control code, draw what the game draws (or nothing). Report which.
3. **Flee the urn:** add a `flee` action (the game's own Escape/Flee command; never a cheat) and an urn rule to the
   default profile: in the urn formations, flee on the first turn unless the urn helper mod is on and the player
   chose to fight (pick the simplest rule that does that; say which). Mod API changes follow the mod API rules
   (bump + changelog). Tests for the rule and the profile parse.
4. **Airship music:** find why the airship rooms play no music (the game's music request for `hiku*`, our music bus,
   the soundtrack toggle, the B356 Esc-menu rule, B470 volumes). Check with developer saves on the airship
   (bridge and deck) by recording audio and confirming music plays (transcript-check per RULES: run the speech/music
   check before calling a passage music). Fix the cause for every room it affects.
5. Tests that fail first for 1, 3 and 4 where code changes.

## Checks

`tools/unity.sh check`; `python3 -I tools/check-test-filter.py "<filter>"` then `tools/unity.sh test EditMode
"Arena|KeyHint|Message|SmartAutobattle|Autobattle|Audio|Music"` (adjust); live pictures and audio with
`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/audit-small-fixes`, developer saves only.

## Not this lane

The arena's look, new autobattle features beyond flee.
