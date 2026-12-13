# B274 speaker-names: mark every speaker's name in subtitles, not only the party's

Owner bug reports (build 150-151, Remastered). Read-only copies in
`/data/projects/ffx-unity/.scratch/owner-2026-12-13e/reports/<name>/` (report.md, screenshot.png, snapshot.txt,
player-log-tail.txt, last-save/):

- `2026-12-13_1504_mcfr01`: "Barthello's subtitles here don't mark the name like for other named characters."
- `2026-12-13_1520_stbv01`: "Similar to barthello, jecht and other character's subtitles don't detect the name
  correctly"

## The cause, as far as the lead read it

`MessageView.SubtitleParts` (lane B250's speaker styles) splits a subtitle's first line off as the speaker only when
it equals one of the saved party members' names (`snap.Save.Members`). Barthello, Jecht, Seymour, Lulu's lines
before she joins, Wakka's at Besaid before the save has him, and every other non-party speaker fail that test.

## Do

1. **Find how the game knows a speaker.** Read where the game's own text marks a speaker line (a name macro, a colour
   or style code, the dialogue's window type, or a name table in the text files; `upstream/ffx-rust/docs/formats/`,
   the message readers, B29 `message-text`, B250 `menu-polish`). Use that source, not a hard-coded list of names (no
   game names in git). If the game has no marker and the name is plain text, read the game's own list of character
   names at run time (the name tables the save, the battle and the text macros use) and match against it, in every
   language.
2. **Fix the class:** every speaker the game names, in every language the game ships, in field cutscenes, battle
   dialogue and movies with subtitles. Never split a line that is not a name (a short first line of ordinary text,
   a choice, a location title).
3. **Census:** a script or EditMode-driven census over every subtitle string the game has (all rooms, battle text,
   all languages): how many first lines become speakers before and after, and the list of new speaker names; check
   the list for false splits. Keep the output in `.scratch/speaker-names/`, not in git.
4. **Tests:** EditMode tests with synthetic text (no game text in git) for the rule: a party name, a non-party
   speaker, a non-name first line, a choice, each language's script. Each fails without its change.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<the touched classes>"`; native checks if native changes.
- Live, developer saves only (`docs/dev-tools.md`): a Barthello or other non-party speaker line and a party line,
  each speaker style (`--subtitle-name-style`), English and one other language, cropped pictures. Look at them
  yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/speaker-names tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/speaker-names/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- the cause, the source the game uses, the change;
- the census numbers (before/after, false splits checked);
- the tests (each failing without its change), the pictures, the sweep;
- an owner-check text.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched") and
  `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/speaker-names`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git (no names, no text); census output and pictures stay in
  `.scratch/speaker-names/`. `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- You may use one subagent (Sonnet or Opus) if useful.
