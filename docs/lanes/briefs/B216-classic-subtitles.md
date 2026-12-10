# B216 classic-subtitles: Classic subtitles the same as Remastered

Owner (2026-12-10 13:5x): "the subtitles for classic view should be the same as those for remastered view."

## What is known

Bare lines (subtitles, prompts, names, battle lines) are drawn by `Runtime/UI/MessageView.cs`, and three rules
there switch on the look (`FFXU.Runtime.Looks.LiveLook.Classic`):
- `HeavyStyle(bare, classic)` (`MessageView.cs:924`, used at `:1461` in `SyncStyle`): Remastered draws B200's heavy
  style (Lato Bold, dark stroke outside the glyph, no shadow); Classic keeps B184's (Lato Semibold, centred outline,
  soft shadow).
- `BandRule(classic, setting)` (`:917`, `BandWanted` at `:957`): the optional soft band (Settings › Interface ›
  "Subtitle background") is never drawn in Classic.
- `RemasteredLook()` (`:963`, used at `:1730` via `BareNameGap`): the B167 gap for a right-anchored bare name tag is
  Remastered only.
History: B154 (band), B167 (name gap), B184 subtitle-look, B200 subtitle-weight; see their entries in
`docs/lanes/BACKLOG.md` and `.scratch/landed/subtitle-weight/` in the main tree.

## Do

1. Make the subtitle look the same in both looks: the heavy style, the band when the setting is on, and the name gap
   all apply in Classic too. Remove the look from these rules (keep the parameters only if something else needs
   them), and update their doc comments and the settings text if it says "Remastered only".
2. Search for any other place where subtitles or bare lines differ by look (USS classes like `message-heavy`, the
   battle subtitle position, `Ui.cs`, `OptionsPanel.cs`, the band texture, mod hooks in `docs/modding.md`) and make
   it the same as well. List every place in the report.
3. Switching F7 mid-line must restyle the line at once (`OnLook`, `:102`), with no per-frame allocation.
4. Update the EditMode tests that pin the old Classic behaviour (search `HeavyStyle`, `BandRule`, `BareNameGap` in
   `Tests/EditMode`), and add one that checks the style, band and gap are the same for both looks.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Message|Subtitle|MsgSkip|LiveLook|TutorialText"`.
- Live (x-boss hidden or x-left): a voiced cutscene with subtitles (e.g. developer save 22 or 7) in Classic and
  Remastered, F7 during a line; and a battle line. Log the style state per look from the player (e.g. a self-test
  line naming font, stroke, band and gap for each look) and show they match. Take pictures of both looks into
  `.scratch/classic-subtitles/` for the lead to check; don't open them yourself.
- `tools/xleft.sh sweep 7 15 27`: Classic sweep pictures may now differ where a subtitle is on screen. Report the
  numbers and which saves show a subtitle.
- Cost: subtitle on screen, Classic before/after: main-thread work, render thread, GPU (mean + p95), 0 B GC.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **Pictures:** don't open image files yourself. Judge results from logs, self-test lines, numbers and tests. If a
  picture must be judged, say so in the report and the lead will have it looked at.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/classic-subtitles`).
    Headless runs are already muted. `--exclusive` runs at most 300 s.
  - Developer saves only (`--devsave=N`). Never use an owner save and never open `~/.config/unity3d/`. Never touch
    windows on this machine's desktop.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git. The game folder, `upstream/` and ffx-rust are
  read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. Code must be
  IL2CPP-safe. `tools/unity.sh` takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working. Don't end
  your turn to wait.

## When done

1. Write `.scratch/classic-subtitles/REPORT.md`:
   - line 1: `ready <sha>` (or `blocked <sha>`);
   - then each cause and fix (file:line), the evidence paths in `.scratch/`, the checks with numbers, the cost
     (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (or "nothing to
     try").
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
4. Stop.
