# B263 ui-leftovers: rename rows seen live, glyph warm-up for mod and game text

Two UI follow-ups left by landed lanes.

1. **The rename rows (B259 follow-up).** B259 changed `ffxu.uss` `.char-rename-row-left` from `stretch` to
   `flex-end`. No self-test opens the Rename characters page (`CharacterRenameView`), so nobody has seen it since.
   See `/data/projects/ffx-unity/.scratch/landed/grid-tidy/REVIEW.md` (read-only), "Follow-ups".
   - Add a self-test (or extend the saves-menu one) that opens Esc › Rename characters on a developer save and
     takes a picture, at 16:9 and 4:3, in both looks.
   - Compare it with `ffxu-dev` before B259 (`git show baa2722a2^:…/ffxu.uss`). If the subtitle no longer lines up
     with the name, fix the rule (or delete the line, as the review suggests). Pictures before/after, cropped.
2. **Glyph warm-up gaps (B250 follow-up e).** `UiWarmGlyphsTests` scans `Runtime/UI` and `Runtime/Operations`
   only. See `/data/projects/ffx-unity/.scratch/landed/menu-polish/REVIEW.md`, "Follow-ups".
   - Lua mod UI: find the strings and symbols the shipped Lua UI files draw (the mods folder FFXU ships), and
     extend the scan, or the warm-up list, to cover them.
   - Game text decoded at run time (names, kernel strings): measure whether the first open of a menu that shows
     them hitches from font atlas growth (first-open main ms with and without a warm-up). Warm what matters only if
     it costs under 1 ms at boot; CJK stays with the per-language fallback fonts.
   - Make the test fail when a shipped Lua UI file uses a glyph that is not warmed.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "UiWarmGlyphs|CharacterRename|UssStyleSheet|Modding"`
  (adjust to the real class names).
- Live, developer saves only: the rename page pictures; first-open timings for item 2.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ui-leftovers tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/ui-leftovers/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; then each item's finding, fix,
pictures, tests (each failing without its fix), timings and the sweep.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "Lua first") and
  `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ui-leftovers`.
  Developer saves only (never `~/.config/unity3d/` or `.scratch/owner-*`). `--exclusive` ≤300 s, windowed. Never
  touch windows on this machine's desktop. Make sure the player is built from your head (`xleft.sh sync`).
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/ui-leftovers/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
