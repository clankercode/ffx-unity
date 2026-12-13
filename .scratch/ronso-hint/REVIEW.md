land with follow-ups
reviewed head 5c3f01614

# B270 ronso-hint review (Opus, high)

Lane: `lane/ronso-hint`, agy Gemini 4 Neon, reported `ready 5fa6bfadb`. This review covers 5fa6bfadb plus
the review fixes below, merged with ffxu-dev at e0314022f (B273 ui-scale, B275 sphere-playback, B268
macalania-cloister).

## Findings

1. **Rule: right.** The Lancet command is the u16 at spoils `actor+0xf88 -> +6`. "Learnt" uses the shared
   `learned_overdrives_into` (the same reader as the menus). "Joined" is ply_save `+0x2c` bit 0. Edge cases:
   - a dead enemy, or one that leaves, drops out through `enemies_changed`;
   - a second copy of the same teacher clears on the same `rage_learnt` (live: 2 marks -> 0 after one Lancet);
   - a non-teacher gets `nil`;
   - with Kimahri not joined (devsave 7) there are 0 marks;
   - a save load mid-session is covered, because `PushState10` fires on change;
   - ×2 and ×4 speeds are event-driven, with no per-update work.

   One judgement call: a KO'd or reserve Kimahri still shows the marks, because the brief keys on "joined".
   Listed as a follow-up for the owner.
2. **Mark: placed like the HP bars.** It uses `follow` with `area="full"` and `y=-8`, through the same
   `Follow()` as B248/B272. It is readable at:
   - 16:9 1920×1080;
   - 4:3 1024×768 at UI 1.5;
   - 21:9 2520×1080 at UI 0.8.

   All three were rechecked on the merged head (with B273's interface scale in). The icon is original: a teal
   medallion with a Ronso face and horn, drawn for this lane, from no game art.
3. **API 10: read-only and version-gated.** `kimahri`, `ronso_rage`, `rage_learnt` and `enemies_changed` are
   nil or absent for API ≤9 mods (tests cover this). Tables are read-only. Events fire only on change. Mod
   alloc is 0 B a frame. **Fixed:** `bare` windows took buttons, lists and `on_key`, and dropped the 92% width
   limit. A bare window now shows only (any of those is a load error) and keeps `maxWidth 92%` (427009cd5).
4. **Cost: the reported +0.4-0.57 ms main and +0.3 ms GPU were real but not the mod's Lua.** A followed
   window was moved by `style.left`/`style.top` every frame. That made UI Toolkit lay out and re-tessellate
   it every frame in `PostLateUpdate.UIElementsRepaintPanels`, a system the `mods` column (0.06 ms) does not
   count. **Fixed** (ed3e34c22): a followed window is now moved by `style.translate` with
   `UsageHints.DynamicTransform`. That is a transform change only: no layout pass and no new geometry. The
   lane's A/B was also confounded:
   - `ModRuntime.ForceOff` turned the whole loader off, not just this mod;
   - GPU clocks moved between windows.

   The self-test now toggles only this mod (`Host.SetEnabled`, e5ad7e685). Under
   `--pc-menu-alloc-trace` it logs each player-loop system per window (ed3e34c22), so the system that grows
   is named.
5. **Game data in git: fixed.** REPORT.md and the test names carried monster and Rage names (f9978f435).
   They now use command ids only. The icon is our own. Nothing was added under `upstream/`.
6. **Tests: they fail without their change.** `Api10BareWindowTakesNoClicksOrKeys` fails with the bare
   guard removed (mutation run, 1 of 2 failed, `.scratch/unity-EditMode.5L6HfSnS.xml`). The lane's API 10
   tests cover the read-only tables, the API 9 gate, nil on non-teachers and the change-only events.
7. **Minor, no change needed:** main.lua builds small tables per event. That is fine because it runs only on
   events.

## Fixes (commits)

- f9978f435 no monster or Rage names in git (REPORT.md, tests)
- 427009cd5 bare windows take no input and keep 92% width (+ test `Api10BareWindowTakesNoClicksOrKeys`)
- e5ad7e685 cost A/B turns only this mod off; logs the UI panels phase
- ed3e34c22 followed windows move by translate + DynamicTransform (−0.34 ms repaint); per-system cost trace
- bfd5b8257 merge ffxu-dev (B273 ui-scale, B275)
- 2ef634d2e docs: bare limits, follow transform, cost trace (modding.md, dev-tools.md)
- e0314022f merge ffxu-dev (B268 macalania-cloister)
- 5c3f01614 merge ffxu-dev (backlog docs only; no code change since e0314022f's checks)

## Checks

- `tools/native.sh clippy`: clean. `tools/native.sh test`: 645 pass / 0 fail / 4 ignored.
- `tools/unity.sh check`: OK on the reviewed code, on bfd5b8257 and on e0314022f.
- `tools/unity.sh test EditMode "ModdingTests"`: 115/115 on bfd5b8257 and on e0314022f (see CHECK6/TEST6 in
  review/steps.log).
- Mutation: bare guard off -> `Api10BareWindowTakesNoClicksOrKeys` fails.
- Live runs on developer saves (x-boss, headless; I looked at every picture):
  - teach (devsave 45, `--battle=30,0,4`, Kimahri in the party): 2 teaching enemies, rage 0x306d; marks
    2 -> 0 after Lancet, both copies; 0 exceptions. Run before the fixes and again on bfd5b8257 (pictures
    `review/shots/before-lancet-v2.png`, `after-lancet-v2.png`).
  - no-teach: 0 marks. Unjoined (devsave 7): 0 marks.
  - shot 4:3 1024×768 at UI 1.5 and 21:9 2520×1080 at UI 0.8, on bfd5b8257: both marks on the heads and
    readable (`review/shots/4x3-ui15-v2.png`, `21x9-ui08-v2.png`).
- `tools/xleft.sh sweep 7 15 27` on the bfd5b8257 player: 3/3 self-checks PASS, 3 exact map/update matches,
  worst mean RGB difference 9.263/255.

## Cost (x-left, `--exclusive` ≤300 s, windowed 1861×1024 Vulkan, 12 s windows, A/B/A/B, this mod only)

Before the fix (5fa6bfadb + e5ad7e685, with the trace on):

| window | mods | mainWork mean/p95/p99 | GPU mean | UIElementsRepaintPanels | frame GC |
|---|---|---|---|---|---|
| off-1 | 0.047 | 4.155 / 6.000 / 7.023 | 3.324 | 0.074 | 1098 B |
| on-1 | 0.072 | 4.525 / 6.438 / 7.375 | 3.509 | 0.447 | 2502 B |
| off-2 | 0.047 | 4.089 / 6.059 / 7.238 | 3.267 | 0.071 | 1087 B |
| on-2 | 0.074 | 4.589 / 6.493 / 7.679 | 3.519 | 0.461 | 2516 B |

Every other player-loop system is flat. srp_render is flat (1.84 / 1.82 ms). Main grows by +0.37-0.50 ms,
and +0.38 ms of that is repaint. GPU grows by +0.19-0.25 ms (re-uploaded geometry).

After the fix (ed3e34c22, x-left, others 0.5% GPU):

| window | mods | mainWork mean/p95/p99 | GPU mean/p95/p99 | UIElementsRepaintPanels | frame GC |
|---|---|---|---|---|---|
| off-1 | 0.039 | 3.287 / 4.759 / 5.496 | 3.046 / 3.698 / 3.713 | 0.056 | 993 B |
| on-1 | 0.060 | 3.551 / 5.210 / 5.887 | 3.151 / 3.715 / 3.729 | 0.094 | 2147 B |
| off-2 | 0.039 | 3.278 / 4.778 / 5.646 | 3.060 / 3.700 / 3.716 | 0.056 | 976 B |
| on-2 | 0.058 | 3.335 / 4.831 / 5.316 | 3.103 / 3.715 / 3.731 | 0.090 | 2093 B |

- Repaint growth went from +0.38 to +0.04 ms. The mod's own Lua is +0.02 ms with 0 B of mod alloc.
- Main grows by +0.06 to +0.26 ms between the two pairs, which is noise.
- GPU grows by +0.04 to +0.11 ms. p95/p99 GPU are flat.
- Render thread is flat (1.15-1.19 ms).
- Frame GC is still about +1.1 KB a frame mean with the mod on, from outside the mods (mods alloc is 0 B). p95
  is equal at 2480 B on both sides. This is a follow-up.

Logs: `review/cost2-player.log` (before, with per-system lines) and `review/cost3-player.log` (after).

## Follow-ups

1. **B272 battle-info must:**
   - move to API 11 (it also claims API 10);
   - build on B270's `bare`, `ronso_rage`, `kimahri`, `rage_learnt` and `enemies_changed`, not duplicate
     them;
   - keep the translate + DynamicTransform move in `ModWindows.Follow`/`Layout` when it merges.

   B272's `Follow()` change (`b is not { OnScreen: true }` hides off-screen battlers) applies to both mods,
   because they share `Follow()`. That is fine, but it must be one rule.
2. **Frame GC:** about +1.1 KB a frame mean while 2 followed windows show, from outside the mods (the mod
   allocates 0 B). It is likely UI Toolkit's own per-frame allocation for dynamic-transform elements. Find it
   with the alloc counter.
3. **Owner's call:** the marks still show while Kimahri is KO'd or in reserve, because the rule keys on
   "joined". Should they show only while he is in battle (`kimahri.in_battle`)?

## Owner check

Ronso Rage hint (B270): load devsave 45 and start battle 30,0,4 with Kimahri in the party. Each enemy that can
teach Kimahri a Ronso Rage he hasn't learnt shows a small teal Ronso medallion just above its head, and it
follows the enemy. Have Kimahri use Lancet on one of them: he learns the Rage, and both marks vanish (the
second enemy teaches the same Rage). Load a save from before Kimahri joins (devsave 7) and start a battle: no
marks. Try the battle at 4:3 and at 21:9, and with Settings › Interface scale small and large: the marks stay
on the heads and readable. The mod can be turned off under Mods.
