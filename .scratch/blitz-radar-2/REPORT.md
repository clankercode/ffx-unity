ready 4cb1686f

# B175 blitz-radar-2

Commits: `043a4241` (radar rotation, goal bars, sizing, tests, docs), `4cb1686f` (`git merge ffxu-dev`, clean).

## 1. Turn rule and goal source
- `BlitzRadar.ResolveAttack` computes the ground-plane unit attack vector from our keeper to the opponents' keeper (`slots[theirK] - slots[ourK]`, slots 5 and 13 for Team A or swapped for `PlayerIsTeamB`). In `bltz0000`/`bltz0002`, worker 7 (slot 5) is placed at `(0, -520, -580)` and worker 15 (slot 13) at `(0, -520, +580)` in both halves, giving attack `(0, +1)` (matching `AtelGetGuideMapAngEx` = `+pi/2`). If teams swap ends or the player controls Team B, the attack vector flips automatically; in the Luca tutorial (`bltz0005`, `FlagTutorial`), slot 5 (worker 7 at `(0, -520, +580)`) is the target keeper we shoot at, so `ResolveAttack` uses `(X[5], Z[5])` and colours slot 5 orange. When keepers are at `(0, 0)` during init or transiently absent, the previous valid attack vector (default `(0, +1)`) is kept.
- `PoolBounds.Map` and `ScreenHeading` apply the proper non-mirrored top-down rotation (`u = -(dx*ax + dz*az)`, `v = -(dx*az - dz*ax)`), turning dots, heading arrows, ball, and holder ring together so the opponents' goal sits on the left edge (orange curved goal bar) and ours on the right (blue curved goal bar).

## 2. Size and clearance
- Target width 27% (min 200 px, max 400 px; `ffxu.uss` and `BlitzRadar.ComputeLayout`), with score and clock overlaid in the empty top corners above the pool circle so the full vertical gap goes to the plot.
- Clamped inside `[34.0%, 77.0%]` of the 16:9 game HUD frame (`310×310 pt`, plot `300 pt` vs old `212 pt` = `1.42×` diameter / `2.0×` area; `465×465 px` at 1080p) so it stays clear of up to 5 top-right stat rows and the bottom-right TIME/score box at 16:9, 4:3, and 21:9 in both looks (Classic keeps square corners and border); wider panels clear of the 16:9 frame grow up to `400 pt`. Dots, holder ring, and goal bars scale with plot size.

## 3. Two text findings (no FFXU code change needed)
- **`Msg Missing:bltz0002 NO.31` / `NO.47`**: Not an FFXU bug. B170 warped to room 352 (`bl/bltz0002`), an unused stub copy of the blitzball script (real matches run room 62, `bl/bltz0000`). Every message in `FFX_Data.vbf`'s `bltz0002.bin` (both `new_jppc` and `new_uspc`) literally contains Square Enix's `Msg Missing:bltz0002 NO.<n> is missing` placeholder, and entry 31 repeats `{13:31}` (Yuna) on all five choice rows.
- **Kana party names (`おてたげ` = Yuna, `ぅずさてつ` = Tidus, `えげぜぜげ` = Wakka)**: Confirmed per B171 (`686ee5ee`, REPORT §4): fresh sandboxes without `--language=en` default to Japanese (`new_jppc`), and `--devsave=N` loads Western saves via raw memcpy without running `isNeedRenamePlayer`/`setDefaultPlayerName`, so both the game and FFXU decode Western name bytes through `ffxsjistbl_jp.bin`. Normal PC save loads rename cleanly; `--language=en` shows English names.

## 4. Checks and pictures
- `tools/unity.sh check` (post-merge `4cb1686f`): `FFXU compile ok`.
- `tools/unity.sh test EditMode "Blitz|UiText|Message"` (`4cb1686f`): **76/76 passed, 0 failed, 0 skipped** (includes 1st/2nd half, Team A/B, tutorial, kick-off/goal transients, non-mirrored top-down camera match, and 16:9/4:3/21:9/32:9 layout clearance).
- `tools/unity.sh build linux64` (`043a4241`): `Succeeded (0 errors)`.
- Live runs (0 exceptions/errors, `log-scan: ok`):
  - `x-boss` headless `--devsave=24 --blitz-warp=62,0 --blitz-drill=0` (1st half, halftime, 2nd half): `.scratch/xleft/20261209-152457-2142100.log`; shots `.scratch/blitz-radar-2/shots/after-xboss-{16x9,4x3,21x9}-{remastered,classic}.png`, `after-xboss-half1-encounter.png`, `after-xboss-half2.png`.
  - `x-left` GPU windowed `--devsave=24 --language=en --blitz-warp=62,0 --blitz-drill=0 --blitz-probe` (`1280x720`, `1024x768`, `1680x720`): exit 0, `.scratch/xleft/20261209-152755-2236783.log`; shots `.scratch/blitz-radar-2/shots/after-xleft-{16x9,4x3,21x9}-{remastered,classic}.png`, `after-xleft-en-choice.png`.
  - Before shots copied for comparison: `.scratch/blitz-radar-2/shots/before-{16x9-remastered,16x9-classic,4x3-remastered,21x9-remastered,half2}.png`.
- Lua-first: stayed in C# (`BlitzRadar` is an existing `Painter2D` vector overlay over the binary `FXBZ` struct; no Lua API change needed).
- Cleaned remote run folders on both `x-left` and `x-boss` (`clean --all`). Left in `.scratch/`: `.scratch/blitz-radar-2/{BRIEF,PROMPT,LEAD-NOTE-1,REPORT}.md`, `.scratch/blitz-radar-2/shots/` (20 cited before/after PNGs), `.scratch/xleft/20261209-{152457-2142100,152755-2236783}.*`, `.scratch/unity-EditMode.w3Nn5PUV.xml`, and `.scratch/unity-{CompileAll.log.N3nzx5mK,BuildLinux64.log.3NPTmUsl}`.
