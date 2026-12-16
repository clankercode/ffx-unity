land with follow-ups
reviewed head df01c4b7c

# B422 grant-party-window: lead review

Reviewer: the lead (the review agent could not be reached; the lead read the diff, the stills and the tests).

## Findings and fixes

1. **Windows over the Esc menu were see-through** (fixed, 05f11da3b). `pc_menu` windows drew the same glass as HUD
   windows (alpha 235). UI Toolkit blends in linear space, so about 25% of the bright page text behind showed through
   the Party Status window (still `150-05f-party-window-dragged.png`). Windows on the Esc menu's layer (`_overPc`) now
   draw an opaque frame in all three styles (Default, Classic, Blitz); HUD windows keep their glass. The frame is
   re-applied when a window moves between layers (`FrameOpaque`). Tests: the pc-layer test asserts alpha 1 over the
   menu and < 1 for a field window; `Api35FrameOverTheMenuIsOpaqueInBothLooks` covers Default/Classic/Blitz.
2. **API numbering** (merge df01c4b7c). ffxu-dev took 34 for B445 room-flags. This lane keeps 35; `CurrentApi = 35`,
   the three `CurrentApi` asserts and the comments now say 34 is B445 (they said B436). `docs/modding.md` has the API 34
   section, then 35.
3. **Merge with B453's shell**: B453 removed ModActionsView's own Back/Resume bar (ShellChrome draws Back/Close now).
   The merge keeps B422's output box and drops the old bar.

## Checks

- Lead fix, before the merge: compile ok; `ModdingApi35|ModWindowFrame|ModWindow|BlitzScorers|SmartAutobattle|...`
  70/70.
- After the merge (df01c4b7c): `tools/unity.sh check` ok; EditMode
  `ModdingApi3|ModWindow|Modding|ModActions|ModOutput|RoomFlags|PauseView|EscShell|AbilitiesUnlearn|CaptureFloat|BlitzScorers|SmartAutobattle|UiOrderTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests`
  440/440.
- Lane: native `grant_ap_sphere_list_matches_the_kernel` ok; live `--selftest-mod-actions` PASS at UI 85% and 150%
  (x-left, developer save 7).

## Follow-ups

- `remember` lasts while the mod runs; a window's dragged spot is not kept across restarts (owner question).
- Stills were taken before the opacity fix; the next build shows the opaque window.
- `EffectBlendMatchDoesNotResizeDictionariesForOpeningDrawCount` failed once early in the lane, then always passed.

## Owner check

> Grant AP & Spheres party window (B422): in Settings › Mods turn on "Grant AP & Spheres" (and "Allow cheat mods").
> Open Esc › Mods › Grant AP & Spheres and tick "Show party status window": a Party Status table (S.Lv, S.Lv total,
> AP now / next with a bar) opens. It stays readable over the Esc menu (no page text showing through), in the field
> and in battle. Drag it, close it with [×], tick the box again: it reopens where you left it. Grant some AP: the
> rows update, and the mod's page shows the whole result in its output box under the rows.

## Pictures

`.scratch/grant-party-window/stills/` (85- and 150- × 05-granted, 05a-party-window, 05f-party-window-dragged,
05g-party-window-reopened); taken before the opacity fix.
