# B261 effect-hold: the B248 growth hold for every effect draw path

B248's review follow-ups (a) and (b). In kami00 the Thunder Plains mist sheets grew mid-update, and the capture held
new vertex slots before the game had written them. The stale colours and UVs were drawn as green and purple bars. The
review fixed it in `EffectDrawView.Build` with three rules:
- the UV rule: `UvSet`, |UV| < `UvLimit` (64);
- `GrowthHold`: a draw that grew since the last update draws only its old vertices, for one update;
- `EffectBlend.Withhold`: held slots are never blended from.

Census bar frames went from 3-15 to 0. See `/data/projects/ffx-unity/.scratch/landed/thunder-plains/REVIEW.md`
(read-only), section 1.

1. **Always-1x draws (follow-up a).** Effects on their own clock (`EffectDrawView.AtOne.cs`: `AtOneTake`, `Keep`,
   `AppendBlend`, `AtOneDraw`) are left out of `Build`, so they never pass through `GrowthHold` or `Withhold`.
   - Find every path that turns captured game effect vertices into a mesh: `Build`, AtOne, and any others, such as
     effect replacements or falling water.
   - Make each one apply the same hold and withhold. Use one shared helper, not a copy per path.
   - The rule is unchanged: same key, same n-th draw of it, same texture; captures more than
     `GrowthHold.MostApart` updates apart are not compared.
2. **The 64 UV limit (follow-up b).** One D0FD58 vertex had a UV of 128.58 and was dropped. Is it stale, like the
   bars, or a real scrolling UV?
   - Census the UVs the game writes for every effect draw over a few rooms with scrolling effects, for example
     kami00, Kilika (kino*), and the save 7 and 45 rooms.
   - Look for real |UV| at or above 64 that are not whole numbers in held slots.
   - If real ones exist, change the rule so they draw and stale slots still don't. For example, a draw whose UVs
     are all far from 0..1 but steady across updates is real. Otherwise keep 64 and write down why.
3. **Tests.** EditMode tests that fail without the fix:
   - an always-1x draw that grows holds its new vertices one update;
   - its held slots are not blended from;
   - the UV rule from item 2 (a real large scrolling UV kept, a stale one dropped).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "FxCaptureCost|GameFrames|EffectDraw|FallingWater|Underwater"`
  (adjust the filter to the real test class names).
- Live, on developer saves only:
  - an always-1x effect at ×2 (the B43 Garuda run: devsave 7 `--battle=8,0,4`);
  - kami00 at ×1 and ×2 if a developer save reaches it (B248 used an owner save; owner saves are off limits);
  - no bars and no missing effect parts in the pictures.
- Cost: effect build main-thread ms before and after (mean and p95) on one effect-heavy scene.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/effect-hold tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/effect-hold/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- then the paths found, the fix, the UV census numbers and your decision, the tests (each failing without its
  rule), the live runs with pictures, the cost and the sweep.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "frame time is
  work") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/effect-hold`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` runs last at most 300 s and are windowed only.
  - Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; pictures, dumps and logs stay in `.scratch/effect-hold/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
