# Lane B536 exchange-stolen-autosale (muse-ember-1.1, effort xhigh)

You are the implementer of lane B536 in the worktree `/data/projects/ffx-unity-wt/exchange-stolen-autosale` (branch
`lane/exchange-stolen-autosale`, from ffxu-dev 347b53a1a, which already has B526 small-ui-fixes-6's spoils layout).
Read the brief `docs/lanes/briefs/B536-exchange-stolen-autosale.md` fully, then `docs/lanes/RULES.md`, and do what the
brief says. You may read the owner reports' text and `snapshot.txt` named in the brief (main tree,
`/data/projects/ffx-unity/.scratch/owner-2026-12-18e/reports/...`); never load or copy a report's saves.

Notes:
- You cannot read images. Take the stills the brief asks for into `.scratch/exchange-stolen-autosale/shots/`, add
  numeric checks of the layout (card rects, visibility) to your report, and list the still paths; the lead looks at them.
- Tests that fail first (red commit or a red log), then the fix. Fix the class (one rule for which cards show in the
  exchange), not the Stolen card alone.
- Players only via tools/xleft.sh (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/exchange-stolen-autosale`), developer saves
  only, never ~/.config/unity3d/. Never touch PIDs 1664712 / 2496191 (owner's players). Never use pgrep -f, pkill -f or
  killall; wait on exact PIDs. Never end your turn to wait on a job: wait on its PID and keep working.
- Before each commit: restore re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/; git add;
  `python3 -I tools/check-privacy.py`; commit. Never push, never run tools/wt.sh land, never edit the main tree.
- Put the exact EditMode filter you ran in `.scratch/exchange-stolen-autosale/filter.txt`, and check it with
  `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` (it must select every changed test class).

Keep `.scratch/exchange-stolen-autosale/STATE.md` current. Finish with `.scratch/exchange-stolen-autosale/REPORT.md`
(line 1 `ready <sha>` or `blocked <sha>`; then what changed, tests red→green with counts, live runs, stills list,
follow-ups), commit it last with `git add -f`, clean the boxes, SendMessage "main" the first line, and stop.
