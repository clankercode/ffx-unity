ready 5a6a59701

**Built (B538).** A folded mod window is its title bar alone: the chevron hid the body while the layout kept
writing the root's height (`ModWindows.cs`). The fold now closes the frame under the title, hides the scroll
holder and sets the height to auto; the expanded size returns on expand, and a corner-grip drag unfolds first.
With `remember`, the fold is kept like the place and size. Also fixed: a resized, never dragged window reopened
at 0,0.

**Census** (`StreamingAssets/mods`): 11 collapsible windows, 7 mods. Only arena-helper has a fixed `height` (420)
and `resizable`; none writes a height per update.

**Tests** (`ModdingFoldViewTests.cs`, 12 new: 1 of 12 passed at 6388114ca, 12 of 12 after 93553c87c): collapsed
height per kind 59 px (spec `height`), 44 (Blitz), 53 (closable + draggable), each back on expand; fold kept over
a close; drag, close, resize while folded; 0 B per tick.

**Checks on 5a6a59701** (ffxu-dev merged, no conflicts): `tools/unity.sh check` (compile ok);
`python3 -I tools/check-test-filter.py "<filter>"` (ok); `tools/unity.sh test EditMode <filter>` with
`ModWindow|ModUi|Modding|ArenaHelper|AllocationWindowsRuleTests|UiOrderTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard`
(456 passed, 0 failed, 1 skipped: `Api41EveryField...` needs `FFX_GAME_DIR`); `tools/unity.sh build linux64` at
ac9fc8be7 (Succeeded, 0 errors).

**Live** (x-boss hidden, devsave 82, build ac9fc8be7; the merge changed no window code):
`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mod-window-collapse tools/xleft.sh --host x-boss run --headless --fresh
--timeout 120 -- --selftest-arena-helper=window --devsave=82 --mods --assume-focus --arena-shots=<dir>
--arena-shot-tag=b538`: exit 0, log-scan ok, `ffx selftest: PASS (folded to its title bar: 51 panel units = 41 px
at 380x520, 0 card rows; back folded after a close; expanded to 380x520, 13 card rows)`.

**Stills** (`.scratch/mod-window-collapse/shots/`, 1280x720; not viewed by me: each line is logged or measured):
- `b538-window-open.png`: the Monster Arena room; the "Monster Arena" window top right, 304x416 px, tabs and cards.
- `b538-window-collapsed.png`: only the title row, same top and right edge; the room shows where the body was
  (92% of the pixels under the bar changed).
- `b538-window-reopened.png`: window setting off, on again: the same folded bar.
- `b538-window-expanded.png`: the full window again, pixel-identical to the open still.
- `b538-fold-strip.png`: those four crops side by side (x 940-1280, y 20-500).

**Lua:** nothing new exposed; host layout behind the existing `collapsible`, `collapsed`, `remember`.

**Not verified:** the cost of the fold click; a real mouse drag or resize of a folded window live. Nothing known
to fail.

**Left in `.scratch/mod-window-collapse/`:** `PROMPT.md`, `before.xml`, the logs (`test-*`, `check*`, `build`,
`live-1`, `post-merge`), `results.py`, `stills.py`, `impl.patch`, `shots/` (15 MB). Run folders are gone from
both boxes.
