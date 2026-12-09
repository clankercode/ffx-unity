# B200 subtitle-weight: heavier subtitles, stroke outside only, no shadow

Owner bug report (2026-12-10 03:39, build 109, Remastered, ×1.5, cutscene at Moonflow North Wharf `genk13`),
read-only copy: `/data/projects/ffx-unity/.scratch/owner-2026-12-10/reports/2026-12-10_0339_genk13/`:
"Subtitles aren't clear enough. They need to be semibold or heavier, and stroke is okay but should only be outside.
no shadow."

Build 109 already has B184 subtitle-look (landed 64ffe2c6, owner check 171): bare lines in Lato Semibold with a
2 px outline and a soft shadow. Read its BACKLOG entry and `docs/lanes/briefs/B184-subtitle-look.md` first.
Code: `Runtime/UI/MessageView.cs` (`SetBare`, about line 1350), `Runtime/UI/Ui.cs` (`InstallFonts`, about line 330),
`Runtime/UI/Resources/ffxu.uss` (`.message-bare`).

## Do

1. **Look at the owner's screenshot** and say what makes the line hard to read: the weight, the outline eating into
   the glyphs (UI Toolkit's `-unity-text-outline` is centred on the edge, so half of it thins the letters), the
   shadow, or the size.
2. **Heavier face:** Lato Bold (OFL, same family as the Regular/Semibold already shipped; add its licence line) or
   a measured heavier SDF dilate, whichever reads better. CJK keeps its bold fallbacks.
3. **Stroke outside only:** the glyph keeps its full fill and the dark stroke sits outside it. With an SDF font this
   is a face dilate plus an outline drawn under the fill, or a second text layer under the first with the outline;
   pick the one that costs least and keeps the letters crisp at UI scale 0.8 and 1.0 and at 3440×1440.
4. **No shadow** on bare lines.
5. Every bare line gets it (subtitles, prompts, names, battle lines), Remastered only; Classic keeps the game's own
   text. The "Subtitle background" band setting still works.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Message|Subtitle|Ui|Font"`.
- Before/after close-ups (cropped, zoomed) of a subtitle over a bright and a dark scene, at 1920×1080 and
  3440×1440, UI scale 0.8: a developer save in a cutscene with subtitles. Pictures in `.scratch/` only.
- Cost: main-thread work, render thread, GPU (mean + p95) with a subtitle showing; zero GC per frame.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/subtitle-weight`).
    Headless runs are already muted: don't pass `--mute`. `--exclusive` runs at most 300 s.
  - Developer saves only (`--devsave=N`; `--battle=...` and `--warp`/room tools reach most places). Never use an
    owner save and never open `~/.config/unity3d/`. Never touch windows on this machine's desktop.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/`. The game folder,
  `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. Code must be
  IL2CPP-safe. `tools/unity.sh` takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background and keep working.

## When done

Write `.scratch/subtitle-weight/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
