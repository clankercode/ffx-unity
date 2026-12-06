ready bad7e2d6

# B91 lua-api-2: Lua mods API version 2

## API 2 (`api = 2` in mod.toml; `ffxu.api == 2`; API 1 mods unchanged)

| Call / field | What |
| --- | --- |
| `ffxu.ui.window(id, spec)` | open/update a placed window (anchor ×9, area safe/full, x/y, width/height, title, show field/battle/menus/always, follow a battler, on_key); items text, row, bar, image (PNG in the mod's folder), button (on_click), list (selected, on_select), space; changed-only rebuilds |
| `ffxu.ui.set(window, item, value)` | change one element by id |
| `ffxu.ui.close(id)` | remove a window |
| `ffxu.keys.bind(name, key, label)` | key through FFXU's key table (refuses FFXU's, the game's, modifiers, other mods' keys); shown in Settings › Controls under the mod's name; player override in settings.toml [keys]; `key` event |
| `ffxu.store` | plain table kept across live reloads and broken scripts; across restarts with `keep_store = true`; 64 KiB / 4096 entries / depth 8 cap |
| `ffxu.state.battlers` / `.enemies` / `.turn` | index, name, hp/max_hp/mp/max_mp (nil for unrevealed enemies until Sensor/Scan), ctb, dead, haste, slow, acting, x/y on screen (nil off screen) |
| `ffxu.state.story` / `.gil` / `.play_time` / `.entrance` / `.room_code` / `.look` | story counter, gil, play seconds, entrance, event name, "classic"/"remastered" |

| Event (API 2) | Arguments |
| --- | --- |
| `battle_end` | seconds, "won"/"fled"/"lost" (won: results shown, or every enemy seen fell or left mid-battle) |
| `turn` | battler index, name |
| `damage` | battler index, amount, kind (hp/heal/mp/miss/immune/overkill) |
| `room_enter` | map id, entrance, place name |
| `look_changed` | "classic"/"remastered" |
| `menu_open` / `menu_close` | "pc"/"esc"/"main" |
| `item_got` | text, count, kind (gil/item/equipment/key_item) |
| `key` | bind name |

Budgets: a mod's first three calls after it loads or reloads get the 100 ms loading budget (one-time warm-up), then
2 ms per frame / 4 ms per event as in API 1.

Limits: 16 windows × 48 elements per mod, 64 list rows, 200-char texts, 8 keys, 300 UI calls per mod per frame
(an uncatchable error past it), 1 MiB images. B62's sandbox and time budgets cover every call.

Bundled proof: `Assets/StreamingAssets/mods/encounters` (Encounter counter; off until Settings › Mods), plus the
`samples/mods/widgets` sample with every element.

## Pictures
In `.scratch/lua-api-2/pictures/`, devsave 7:
- x-left windowed (1861x1024 Vulkan):
  - `field.png`: Hello (API 1 panel), Widgets (every element) and the Encounter counter.
  - `field-clicked.png`: after the self-test clicked the button ("Clicked 1 times") and list row 2 ("Classic look").
  - `field-edited.png`: after the live edit, the counter titled "Encounters (edited live)".
  - `battle-piranhas.png`, `battle-piranhas-later.png`: `--battle=3,0,0`, HP windows following each party member.
  - `battle-garuda.png`, `battle-garuda-later.png`: `--battle=8,0,4` (Garuda), 25 s in battle.
- `xboss-215708/` (x-boss hidden, run A after the B92 merge, 1ba030a5): field, clicked, edited, battle (the
  opening shatter with B92's lettered Piranha A/B in the CTB list and the windows on top), battle-later,
  field-after-battle (Battles 1, Won 1 / 0 / 0, Gil from battles 1, last won in 15 s).
- `xboss-200151/` (x-boss hidden, run A on b0f8402f): the same six steps, ending with `field-after-battle.png`:
  back in the field, the counter reads Battles 1, Won / fled / lost 1 / 0 / 0, Gil from battles 1, last won in 15 s.

## Live-edit proof
The self-test rewrites `local TITLE = "Encounters"` in the bundled counter's main.lua while H has hidden it:
- x-boss hidden, run A after the B92 merge (1ba030a5, 21:57): Hello's edit shown in 0.26 s; the counter's live edit
  reloaded in 0.46 s with the store kept, H showed 'Encounters (edited live)'.
- x-boss hidden, run A on b0f8402f: written 20:03:10.770, reloaded 20:03:11.032 (0.26 s), still hidden (store kept),
  H showed 'Encounters (edited live)' 20:03:11.129.
- x-left `--exclusive` 18:54: written 18:54:49.231, reloaded 18:54:49.509 (0.28 s), H showed it 18:54:49.609.
- x-left windowed, run B (Garuda): written 18:35:28.816, reloaded 18:35:29.141 (0.32 s), H showed it 18:35:29.462.

## Which box each passing run used
| Run | Box | Result |
| --- | --- | --- |
| A: field, clicks, live edit, `--battle=3,0,0`, counter, cost | x-boss hidden (1ba030a5, after B92, 21:57) | PASS: 3 turn + 5 damage events, won 1/0/0 |
| A (before the B92 merge) | x-boss hidden (b0f8402f, 20:01) | PASS |
| A with cost, before the gil fix | x-left `--exclusive` (18:48) | PASS (the cost table below) |
| B: `--battle=8,0,4` Garuda | x-left windowed (18:33) | PASS |
| Sweep 7 15 27 | x-left | 3/3 exact |

After 19:00, run A on x-left failed three times at steps that have nothing to do with the mods, while x-left also ran
release 068's reruns and other lanes' runs. Once its virtual button click never arrived in any of 3 tries (the UI
picked the button, but no click event followed). Per the lead, run A then ran hidden on x-boss.

## Cost, mods on and off
x-left `--exclusive` (others 0.5% GPU), Besaid beach, 600 game updates per window, the 4 sample mods on (Hello,
Battle log, Widgets, Encounter counter). Main-thread work minus waits, render thread, GPU; mean / p95 / p99 in ms:

| Window | mods | mainWork | render | gpu |
| --- | --- | --- | --- | --- |
| off-1 | 0.000 / 0.001 / 0.001 | 1.670 / 2.535 / 2.800 | 0.673 / 0.836 / 0.987 | 1.734 / 2.103 / 2.135 |
| on-1 | 0.069 / 0.388 / 0.418 | 1.754 / 2.975 / 3.263 | 0.702 / 0.840 / 0.920 | 1.801 / 2.097 / 2.121 |
| off-2 | 0.000 / 0.001 / 0.001 | 1.738 / 2.658 / 2.973 | 0.675 / 0.860 / 0.966 | 1.752 / 2.101 / 2.131 |
| on-2 | 0.065 / 0.377 / 0.402 | 1.724 / 2.926 / 3.191 | 0.657 / 0.811 / 0.867 | 1.739 / 2.098 / 2.126 |

Mods: +0.07 ms mean, p95 0.38 ms (the update-handler frames, 30 a second), 0 B allocated. Render and GPU flat.
Time between frames (beside it): 2.53-2.63 ms mean.

The x-boss hidden run A (b0f8402f, shared and busy box, so main-thread work is noisy) agrees on the mods' share:
mods 0.061 / 0.493 / 0.591 and 0.057 / 0.483 / 0.576 ms on, 0.000-0.001 off, 0 B allocated. After the B92 merge
(1ba030a5): mods 0.042 / 0.410 / 0.507 and 0.032 / 0.381 / 0.468 ms on, 0.000-0.002 off, 0 B allocated; render
0.466 vs 0.453 and 0.401 vs 0.384 ms mean, GPU 0.845 vs 0.810 and 0.788 vs 0.757 ms (busy box).

## EditMode
- Filtered `ModdingTests|FfxuKeysTests|PcMenuTests`: 114/114 on b0f8402f and on 1691abfa (merged ffxu-dev 5e38ae8e) (incl. BattleOutcomeReadsWonFledAndLost,
  WarmUpCallsGetTheLoadBudgetThenTheEventBudget, AHostPauseAloneDoesNotStopACall).
- Full suite after the B92 merge and the warm-up test fix (1ba030a5): 1648 total, 1641 passed, 0 failed, 7 skipped.
- Full suite after merging ffxu-dev (2fbe1bb0): 1578 total, 1571 passed, 0 failed, 7 skipped.
- The last ffxu-dev merge (bad7e2d6) brought docs and AtelVmShadowTests only.
- The NativeCapsStopHugeAllocationsAndPatternDos flake: counts instructions (steps), not time.

## Sweep
`tools/xleft.sh sweep 7 15 27`: 3/3 PASS, exact map/update matches, mean RGB diff 6.9 / 9.3 (within 12/255).

## Merged with B92 (multipart-battle, e66b331e)
- One `ffxu.state.battlers` table for every mod (API 1 and 2): B92's list (minions and many-part bosses included)
  with B92's `letter` and `targetable` fields plus this lane's ctb, haste, slow, acting, revealed, x/y; `.enemies`
  and `.turn` stay API 2. Documented once in docs/modding.md.
- B92's LateUpdate kept: the budgets and warm-up count per call, not per Unity callback, so they don't need Update.
- `battle_end`'s result still reads the snapshot's battlers, not B92's view list: a minion that never falls must
  not turn a won battle into "fled".
- Tests: AnApi1ModKeepsApi1 now expects API 1 to have `battlers` (B92) but no API 2 fields; B92's
  BattlersStateExposesFoesWithLettersAndIsReadOnly passes on the merged table.
- WarmUpCallsGetTheLoadBudgetThenTheEventBudget ran past the real 100 ms load budget on a loaded box (load 10);
  the test now sets a roomy load budget and checks only the switch to the event budget.

## Shared code touched
FfxuKeys.cs (mod keys refused / reported in conflicts), OptionsPanel.cs (Mod keys section), ModKeys.cs (new, core),
ModHost.cs (the warm-up budget; every mod), ModBudget.cs (FreeSteps; every mod).

## Fixes found by the live runs
- battle_end said "fled" for won battles: dying monsters leave the battler list; BattleOutcome counts an enemy gone
  mid-battle as fallen (11bb5067; run log "won: 2 enemies seen, 2 fell").
- The Encounter counter's gil read 0: the gil reaches the party on the results screen, after battle_end; it counts
  the first rise after the battle (92d8e563).
- Widgets was stopped on its first update on a loaded box (CPU 93%, 4 ms event budget): the warm-up budget
  (259eb344).
- Widgets' ~200-instruction update was stopped at the battle's start on busy x-boss (a host pause, not the mod): a
  call over its time is stopped only after FreeSteps (20,000) of work (b0f8402f); test
  AHostPauseAloneDoesNotStopACall. An endless loop still stops within its budget.
- The self-test closes the results screen with Enter, and retries a virtual click that a busy shared desktop
  dropped (3 tries, each logged; a second count still fails).

## API 3 should add
- Text input fields and sliders (settings screens built in Lua).
- Writing to the mod's own folder (logs, exports) under a size cap.
- Pad (controller) navigation of mod windows and pad binds.
- Per-element tooltips and hover events; drag to move a window (position kept in the store).
- Battle commands read-only: the chosen command/target, and the CTB order list.
- Timers (`ffxu.after(seconds, fn)`) on game time.
