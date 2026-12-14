ready c4f21c0fe

## Shared smooth HUD keep-out rule

Added `FFXU.Runtime.UI.HudAvoidance` (`HudAvoidDir`, `HudKeepOut`, `HudAvoidance`), one pure zero-allocation rule shared across every HUD piece that can meet:

- **Curve:** `SmoothPush` is `0` beyond `margin` (`3 × gap`, min `16 px`), ramps C¹-smoothly (`gap * (p / m)^(m / gap)`, slope in `[0, 1]`) weighted by orthogonal `SmoothProximity`, and guarantees exact `gap` clearance on contact/overlap.
- **No jitter:** `Resolve` runs once per keep-out from un-offset `baseRect` (no feedback loop), ordered edge-first (`Up`, `Down`, `Left`, `Right`) then `Vertical` floating pieces, then temporally eased (`EaseAlpha`, 16 s⁻¹).
- **Wired pieces:** `BattleHudView` (command menu, tabs, help box with hidden-visibility fix, party HP, CTB bar pushing left, camera bar, enemy OD), `MapView` (minimap + caption), `FpsHud`, `BoosterView`, `ModHudView` / `HudFollowLayout` (boss band + fiend plates), `ModWindows` (`TickAnchored` → `ModHudView.Tick` → `TickFollow`) and `FollowPlacement`.
- **Left-side Lua panels:** moved bundled `encounters` counter (`anchor = "top_left", y = 56, width = 230`) off the top-right minimap and reworked `capture-helper` into a left-side battle panel (`"capture"`, deduplicated `Name  x/10` rows). Added `EnemySig.Name` in `ModState.RonsoTracker` so rows update once names decode. Avoidance stays in C# for zero-alloc UI Toolkit layout; counter/capture remain bundled Lua mods.

## Tests

- **Fail before (`HudAnimAvoidanceTests`, 0/5):** 28 reversals on stationary fiend near command menu; 8.50 px snap; 7.98 px/frame two-fiend snap; `encounters` at `TopRight`; `capture-helper` opening 3 follow windows.
- **Pass after:** `tools/unity.sh check` ok; `tools/unity.sh test EditMode "BossBar|HudAnim|Modding|BattleHud|Capture|Minimap|FollowPlacement"` **266/266 passed** (0 failed, 0 skipped; 0 B steady-state alloc).

## Live x-left checks & sweep

- **Sin `sins02_a` (`--devsave=109 --battle=77,0,1`, Exoray A over command menu, 60 fps clips):** Remastered (`sin-exoray-rem.png`, `sin-exoray-rem-60fps.mp4`, 235 frames, median 16.7 ms, max Δy 1.50 px) and Classic (`sin-exoray-cls.png`, `sin-exoray-cls-60fps.mp4`, 232 frames, median 16.7 ms, max Δy 1.50 px).
- **Calm Lands (`--devsave=82 --battle=57,0,0 --minimap=on` with `boss-bars`, `capture-helper`, `encounters`):** Remastered 16:9 (`calm-field-rem.png`, `calm-capture-rem.png`), Classic 16:9 (`calm-field-cls.png`, `calm-capture-cls.png`), Classic 21:9 (`calm-field-cls-21x9.png`, `calm-capture-cls-21x9.png`).
- **Sweep:** `sweep 7 15 27` **3/3 PASS** (exact match; means 9.224 / 6.889 / 6.681).
- **Left in `.scratch/hud-overlaps/`:** 10 cited pictures/clips plus `PROMPT.md`/`REPORT.md`; `xleft.sh --host x-left clean --all` freed 638 MB.

## Owner check

In Sin (`sins02_a`, Exoray near command menu) and Calm Lands with `boss-bars`, `capture-helper`, and `encounters` on in both looks (F7): Exoray's bar glides smoothly above the command menu without jitter, `Capture` sits left clear of fiend bars at 16:9 and 21:9, and `Encounters` stays clear of the minimap.
