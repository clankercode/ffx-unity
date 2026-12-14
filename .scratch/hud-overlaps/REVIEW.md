land
reviewed head c8ac38216

## Findings

1. **Keep-out rule (`HudAvoidance.cs`, `HudFollowLayout`):**
   - `SmoothPush` and `SmoothProximity` are strictly `0` beyond `margin`, C¹-smooth and monotone with `0 <= f'(p) <= 1`, and guarantee exact `gap` clearance at contact/overlap.
   - **Found & fixed (1):** `HudAvoidance.Resolve` ran `Up`/`Down`/`Left`/`Right` once in fixed order and `Vertical` in a single bottom-to-top pass. A `Left`/`Right` push that moved a piece horizontally into an `Up`/`Down` keep-out's X span left it overlapping; a `Vertical` push downward (e.g. top-of-viewport fiend stack or boss band + fiend below) landed directly on a lower `Vertical` keep-out; and `ScreenEdge == 0` directional keep-outs snapped `178 px` across the obstacle from the far side while top-blocked `Vertical` approaches could teleport before contact.
   - **Plain limit:** When two opposing keep-outs (e.g. top `Down` + bottom `Up`, or `Right` + `Left`, or a full-height vertical fiend stack) leave less than `pieceSize + 2 * gap` between them, no vertical/horizontal position clears both; `ClampToViewport` keeps the piece wholly on screen at the cost of overlapping the pinched keep-out.
   - **Screen sizes & panel scale 0.80:** Verified at `1280x720`, `2560x1080` (21:9), and `2625x1347` at panel scale `0.80` (logical `1600x900`, `2133x900`, `1754x900`) plus `1280x720@1.00`: zero pieces pushed off screen and zero overlaps.
2. **Shared code (`ModWindows`, `ModHudView`, `FollowPlacement`) & hidden pieces:**
   - **Found & fixed (2):** `MapView._corner` is an always-flex layout placeholder that `MapView.Show` never hides when the minimap is off, emitting a phantom top-right keep-out whenever `includeMinimap` was true. `HudAvoidance.TryElementRect` checked only `src.resolvedStyle` (missing inline same-frame hides and hidden ancestors such as `TabsElement` under closed `BattleMenuView.Panel`), `BattleHudView.CollectKeepOuts` did not guard on `menu.PanelOpen`, and `FpsHud._cardInstance` stayed null after disable/re-enable.
   - **Found & fixed (3):** `ModWindows.TickAnchored` ran `AvoidAnchored` unconditionally on every anchored `ffxu.ui.window`, moving fixed-anchor user mods that never asked to avoid the HUD. On `Top`/`Bottom`/`Left`/`Right`/`Center` anchors, `AvoidAnchored` wrote `marginLeft`/`marginTop` (triggering per-frame UI Toolkit layout rebuilds and causing runaway feedback on `Bottom`/`Right` anchors where Yoga ignores `marginTop`/`marginLeft`), and deadband skips desynced `AvoidOffset` from the applied transform. `ModHudView` also applied `_followGroups[0].Model.AvoidHud` to all follow groups and ignored `AvoidHud.None` in `PlaceAnchoredGroup`.
3. **Cost:**
   - Zero heap allocations per frame in steady state (`HudAvoidance.Resolve`: `0 B` over 120 calls; `HudAvoidance.TryElementRect`: `0 B` over 120 calls; `HudFollowLayout.Place` with 4 fiends + boss band + 7 keep-outs: **`3.57 us/frame`**, **`0 B`** over 1000 frames).
   - Zero per-frame UI Toolkit layout rebuilds while still or moving: `AvoidAnchored` reads `v.Root.layout` directly and writes `style.translate` only (with `UsageHints.DynamicTransform` and settled-offset tracking), skipping style writes once settled.
4. **Capture panel & encounter counter:**
   - **Found & fixed (3):** `capture-helper/main.lua` treated `e.name or "?"` as blank when `ModRuntime` supplied `""` before name decode; now displays `"?"` and updates cleanly to the decoded name via `RonsoTracker` (`EnemySig.Name`).
   - Verified clear of fiend bars and party HP at 16:9 and 21:9; encounter counter stays clear of the minimap with minimap both on and off.

## Fixes

- `35c1dcc75` — `HudAvoidance.Resolve` bounded second edge pass on horizontal shift, top-to-bottom downward `Vertical` cascade (skipping obstacles the piece sits cleanly above), far-side non-snap guards, and `1280x720` / `21:9` / `2625x1347` @ `0.80` coverage. Tests `ResolveClearsTwoSimultaneousKeepOutsAcrossAxesAndVerticalStacks` and `FloatingFarSideAndTopBlockedVerticalApproachesDoNotSnap` failed before (`178 px` snap; `Up` overlap after `Left` push) and pass after.
- `68d26e715` — `MapView.MinimapShown` gating minimap keep-outs and `UnderMinimap`, inline + ancestor display/opacity checks in `HudAvoidance.TryElementRect`, `menu.PanelOpen` guard in `BattleHudView.CollectKeepOuts`, and `FpsHud._cardInstance` restore on re-enable. Tests `HiddenElementsAncestorsAndSameFrameHidesEmitNoKeepOut` and `OffMinimapCornerPlaceholderEmitsNoKeepOut` failed before and pass after.
- `c8ac38216` — `avoid_hud` option on `ffxu.ui.window` (defaults `false` for fixed anchors, `true` for follow windows; bundled `encounters` and `capture-helper` opt in; documented in `docs/modding.md`), `layout`-based translate-only `AvoidAnchored` (no drift, no `margin` layout rebuilds, viewport clamped), per-group `AvoidHud` in `ModHudView`/`HudFollowLayout`, and empty-name `"?"` fallback in `capture-helper/main.lua`. Tests `FixedAnchorUserModStaysPutAndAvoidAnchoredRightAnchorDoesNotDiverge`, `CaptureHelperShowsQuestionMarkForEmptyNameBeforeDecode`, `PerGroupAvoidHudNoneStaysUnpushedBesideMoveUpGroup`, and `BattleAvoidanceCostAndAllocationsWithBossBars` failed before and pass after.

## Checks and pictures

- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "BossBar|HudAnim|Modding|BattleHud|Capture|Minimap|FollowPlacement"`: **275/275 passed** (0 failed, 0 skipped).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Live on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hud-overlaps-review`, player `c8ac38216`, developer saves only):
  - Sin `--devsave=109 --battle=77,0,1`: Remastered (`review-sin-rem.png`, `review-sin-rem-60fps.mp4`, 232 frames, median `16.7 ms`, max Δy `1.00 px`, no jitter) and Classic (`review-sin-cls.png`, `review-sin-cls-60fps.mp4`, 230 frames, median `16.7 ms`, max Δy `1.00 px`, no jitter).
  - Calm Lands `--devsave=82 --battle=57,0,0` with `boss-bars`, `capture-helper`, `encounters`: Remastered 16:9 `--minimap=on` (`review-calm-rem-field.png`, `review-calm-rem.png`), Remastered 16:9 `--minimap=off` (`review-calm-nomini-field.png`, `review-calm-nomini.png`), Classic 16:9 `--minimap=on` (`review-calm-cls-field.png`, `review-calm-cls.png`), Classic 21:9 `--minimap=on` (`review-calm-cls-21x9-field.png`, `review-calm-cls-21x9.png`).
- Sweep: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hud-overlaps-review tools/xleft.sh --host x-left sweep 7 15 27` — **3/3 PASS** (3 exact map/update matches; means `9.225` / `6.888` / `6.681`).
- Cleaned x-left (`tools/xleft.sh --host x-left clean --all`, freed `528M`) and local temp player/logs. Left in `.scratch/hud-overlaps/`: the implementer's 10 files plus the 12 cited `review-*` stills/clips and `PROMPT.md`/`REPORT.md`/`REVIEW-PROMPT.md`/`REVIEW.md`.

## Follow-ups

- None blocking landing. If draggable user mod windows are added later, keep `AvoidHud = false` on player-dragged windows so manual placement is never overridden.

## Owner check

In Sin (`sins02_a`, Exoray A above the command menu) and Calm Lands (`boss-bars`, `capture-helper`, `encounters` enabled) across Remastered and Classic (F7), 16:9 and 21:9, and minimap on/off: Exoray A's bar stays steady above the command menu with no jitter, `Capture` sits top-left clear of fiend bars and party HP with decoded names, `Encounters` stays clear of the minimap, and fixed-anchor user mods without `avoid_hud = true` stay at their chosen anchor.
