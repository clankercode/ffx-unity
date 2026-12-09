# B184 subtitle-look: clear semibold subtitles without the black band

Owner bug report (2026-12-09, build 103, Remastered), a read-only copy under
`/data/projects/ffx-unity/.scratch/owner-2026-12-09/reports/2026-12-09_1600_luca01/`:
"The dialog subtitles and similar messages look bad with the black behind them. They should just use a clear
semibold font (similar to original game's text)."

Code: `Runtime/UI/MessageView.cs` draws the game's message windows and the bare subtitle lines. In Remastered
(`BandWanted`, about line 685) a bare line gets a black band behind it (`BandTexture`, 9-sliced, feathered).
`Runtime/UI/Ui.cs` `InstallFonts` loads `Resources/Lato-Regular` for all FFXU UI, with CJK fallbacks
(`LoadCjkFonts`). Earlier lanes on this text: B16b message-fixes, B29 message-text, B47 tutorial-text, B144
text-wrap, B160 battle-fixes (battle subtitles).

## Do (fix the class: every bare line the game shows, not only luca01)

1. Find every kind of line that gets the band: cutscene subtitles, battle subtitles, bare system lines
   ("Obtained …", tutorial lines without a window). Write the list down with the code path for each.
2. Replace the band with legible text on its own: a semibold face (Lato Semibold or Bold is already OFL and fine;
   ship it in `Resources/` beside Lato-Regular with its licence) with a soft outline or drop shadow, so it reads on
   bright and dark scenes alike. Look at the game's own subtitle text (Classic look) for weight, size and colour, and
   match it closely.
3. Keep the CJK fallbacks working (Japanese, Korean, Chinese text keeps its glyphs and weight).
4. A setting is fine if the band is still wanted by someone: Settings › Interface › "Subtitle background" (off by
   default). Classic look stays the game's own text.
5. Pictures before/after in `.scratch/`: luca01 (bright square), a dark room (e.g. a cloister or night scene), a
   battle subtitle, and one Japanese line; 16:9 and 21:9.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Message|Subtitle|Text|Ui"`.
- `tools/xleft.sh sweep 7 15 27`.
- Cost: main-thread work, render thread and GPU (mean + p95) on a scene with subtitles, before and after.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's report** is a read-only copy: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into it. Its save stays where it is: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/subtitle-look`).
    Headless runs are already muted: don't pass `--mute`.
  - Developer saves only (`--devsave=N`; `--battle=...` and `--warp`/room tools reach most places). Never use an
    owner save and never open `~/.config/unity3d/`.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/`. Fonts must be OFL or
  similar (no GPL/LGPL).
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. Code must be
  IL2CPP-safe.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background and keep working.

## When done

Write `.scratch/subtitle-look/REPORT.md`:
- line 1: `ready <sha>`;
- then the list of line kinds and paths, the fix (file:line), the font and its licence, the before/after pictures'
  paths in `.scratch/`, the checks with numbers, the cost, and the owner-check text (what to try in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
