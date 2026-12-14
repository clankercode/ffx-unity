# B337 speaker-names-2: every speaker named, from first principles

Owner bug reports (build 177, Remastered):
- 2026-12-14 10:20 `mtgz02`: "Dialogue subtitles still lack proper name formatting and detection. should be done
  from first principles." (`.scratch/owner-2026-12-14-c/reports/2026-12-14_1020_mtgz02/`)
- 2026-12-14 18:52 `bvyt13` (Bevelle, the fayth's chamber): "'Fayth' here in the subtitles is a name but isn't
  highlighted like one". (`.scratch/owner-2026-12-14-f/reports/2026-12-14_1852_bvyt13/`; its snapshot's `Messages`
  section has the window's raw text: the first line is the speaker in plain characters, then a line break.)
- Read `report.md`, `snapshot.txt` and `player-log-tail.txt` only (main tree paths above).

## What we know

- Lane B274 `speaker-names` (landed e68017f18; notes in `/data/projects/ffx-unity/.scratch/landed/speaker-names/`,
  text files only) marks a first line as the speaker when it is name macros only (`13` party name, `19`/`1a` the
  name dictionaries, sections 6 and 7 of `g_MacroDic`), or plain text that equals a dictionary entry or a party
  name (`native/ffx-unity-core/src/message_text.rs`, `speaker_line`, `plain_name`; `MessageView.SubtitleParts`).
- Its report lists the misses: about 40 distinct English plain-text speakers (the fayth, minor NPCs) plus the
  Japanese stadium announcer; it left them because matching them needed a name list. The census tools are in
  `.scratch/landed/speaker-names/` (`census.txt`, `census.json`, `census-plain-en.txt`, its `tools/census.py`).

## Do

1. **Find what makes a line a speaker in the game itself**, without a name list (no game names in git). Look at the
   bytes around every known speaker line and every known miss: window type and position, colour or style codes,
   the line's length and shape, what follows it (a voice cue, a line break then words), the dialogue's script
   opcodes (the window open/print calls and their arguments, B29 `message-text`, the Atel readers), and other name
   sources the game loads (other macro sections, the kernel's names, the battle's names). Write down what you
   tested and what each told you.
2. **Pick the rule** that splits every real speaker and nothing else (no titles, tutorial headings, choices,
   location names, short first lines of ordinary words), in every language the game ships, in field cutscenes,
   battle dialogue and subtitled movies. Prefer a signal the game itself uses over a heuristic; if a heuristic is
   needed, make it narrow and census it.
3. **Census** with B274's tools: before and after per language, the new speaker names, and a hand check of every
   new split for false positives. Output in `.scratch/speaker-names-2/`, never in git.
4. **Tests:** native and EditMode tests with synthetic bytes (no game text in git) for each case the rule handles
   and each case it must refuse; each fails without its change. B274's tests still pass.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux`, `build linux`, `install-unity` if native changes.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "MessageView|MessagePages|GameUi|Shadow|Subtitle"`.
- Live, developer saves only (`docs/dev-tools.md`): the fayth's line in `bvyt13` (or another fayth chamber) and one
  other former miss, plus a party line, each speaker style (`--subtitle-name-style`), English and one other
  language; cropped pictures in `.scratch/`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/speaker-names-2 tools/xleft.sh --host x-left sweep 7 15 27` stays exact.

## Report

Write `.scratch/speaker-names-2/REPORT.md`:
- line 1: `ready <sha>` or `blocked <sha>`;
- what tells a speaker line apart (with evidence), the rule, the census (before/after, new names, false splits),
  tests (fail before, pass after), live pictures, sweep, what still misses and why;
- an owner-check line ("try in build NNN: …").

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/speaker-names-2`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- No dialogue text or other game-derived dumps in git; byte values in synthetic tests are fine.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/speaker-names-2`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - Windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- **Processes:**
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it.
- **Before each commit:**
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Commit each working step. If `ffxu-dev` moves, merge it (keep both sides).
