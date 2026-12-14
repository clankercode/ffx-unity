# Review and fix B361 swim-hint (agy Gemini 4 Neon, high)

You own the independent review of lane B361 in `/data/projects/ffx-unity-wt/swim-hint` (branch `lane/swim-hint`).
The implementer (glm-5.4) reported `ready 61ea35462`; its report is `.scratch/swim-hint/REPORT.md`; the brief is
`docs/lanes/briefs/B361-swim-hint.md` (owner: the "Z: Surface / X: Dive" hint in `bjyt02` should use the key glyphs
and be left-aligned). The diff is `git diff ffxu-dev...HEAD` (19 files, about 1060 lines): a key-hint rule and
`ButtonCodes` overload, a `MessageView` badge block for game windows whose lines are each one key and its words,
`ffxu.uss` rules, a swim-hint self-test, and seven FFXU hint lines moved to `ButtonGlyphs`.

## Do

1. First merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. The rule: which game windows does it now catch? Scan every message the game can show (the text census or the
   message tables FFXU already reads) and list each window the rule turns into a block. Any false catch (a
   sentence, a choice list, a tutorial page, a name entry, a Blitzball or Al Bhed window) is a blocker. Windows with
   a key inside a sentence must look exactly as before.
3. The block: badges follow the device and the bindings (keyboard, Xbox, PlayStation, a rebound key) and update on
   a device change; left alignment; placement bottom right with a sensible margin from the screen edge at 16:9,
   21:9, 4:3, 1280×720 and 1920×1080, Interface scale 100% and the largest, both looks; no clash with B349
   `hud-overlaps` rules. The keyboard picture (`.scratch/xleft/swim-hint-keyboard.png`) shows the block very close
   to the bottom edge and without the window's panel: decide whether that matches the game's window and the brief.
4. The seven hint lines (sphere grid footer ×2, abilities, equipment, aeon pages ×2, arena footer): each shows the
   right key for its action on keyboard and pad, and redraws on a device or binding change. They were not looked
   at live: look at them.
5. Cost: the rule runs only when a window's text changes (no per-frame parsing or allocation); idle field 0 B.
6. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "ButtonCodes|ButtonPrompt|Hint|Hud|Swim|KeyHint|MessagePages|
  MessageView|SphereGrid|Abilities|Equipment|ExtraMenus|Arena"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/swim-hint-review`, developer saves only: the swim-hint self-test
  on developer save 104 (keyboard, Xbox, PlayStation), and the seven hint lines on one developer save. Look at the
  pictures yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/swim-hint-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/swim-hint/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks, follow-ups and the owner-check line. Commit it last
(`git add -f` for REVIEW.md only, then commit it), then stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git (no pictures, no game text); clean the boxes after (`--host x-left clean --all`,
  `--host x-boss clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
