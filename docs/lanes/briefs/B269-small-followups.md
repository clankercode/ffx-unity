# B269 small-followups: B263 (a) and B262 (a), (b), (d)

Four small follow-ups from two landed lanes. Background (read-only):
- `/data/projects/ffx-unity/.scratch/landed/ui-leftovers/REVIEW.md` (B263, "Follow-ups");
- `/data/projects/ffx-unity/.scratch/landed/farplane-polish/REVIEW.md` (B262, "Follow-ups").

1. **Boot glyphs over several updates (B263 a).** The per-language boot glyph warm-up costs 0.67-1.0 ms in one
   update (German and Spanish sit at the 1 ms limit; the whole boot warm-up is about 4.9 ms). Spread that work over
   the existing `_warmStep` steps so no one update spends more than about 0.5 ms on glyphs. Menus must still open
   with no first-open atlas growth: `--selftest-glyph-warmup` must stay PASS, and its numbers go in the report.
2. **ActorFadeDepth sizing test (B262 a).** `ActorFadeDepthTests` cover only the helpers. Add a test of `Prepare`'s
   real sizing: a size change rebuilds the target at full resolution and retires the old one. It must fail if
   `Prepare` keeps the old size.
3. **Far-fly warmth vs fade (B262 b).** `PyreSmokeMath.FarWarmth` starts at 20 px, the far fade at 13 px, so flies
   at 13-20 px get some warmth without any fade. Align the warmth start to the fade start, unless the game's far flies
   show it should stay; say which and why. Near flies, bursts and `--no-far-fly-fade` must stay exactly unchanged,
   with a test.
4. **Docs (B262 d).** `docs/dev-tools.md`: `--farplane-cam` takes a from-point and a look-at point, not euler angles.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode
  "UiWarmGlyphs|ActorFadeDepth|PyreFarFly|PyreSmoke|FieldPyreflies"` (adjust to the real class names).
- Live, developer saves only: `--selftest-glyph-warmup` in German and Spanish (the per-update glyph ms before and
  after); ikai06 by room warp from devsave 51 (warp 193), Remastered, far flies (one picture before and after).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/small-followups tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/small-followups/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- then each item's change, the test (failing without its change), the numbers and pictures, and the sweep.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "Lua first") and
  `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/small-followups`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` runs last at most 300 s and are windowed only.
  - Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs
  run in the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/small-followups/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
