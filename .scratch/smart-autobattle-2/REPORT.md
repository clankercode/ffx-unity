ready 22ae33440 (report 48762b046)

# B523 smart-autobattle-2 — report

Base 6294420ed; ffxu-dev merged at 230487acf (still current at closeout).

## What was built

1. **Budget-stop class fixed** (`lib/rules.lua`, `main.lua`): `when` terms compiled/cached;
   per-turn command maps, enemy aggregates, KO list built once; decide/redraw sliced (3/12/8);
   panel rebuilds off heavy click paths. Worst case (120 rules, 8 enemies, 40 commands) in budget.
2. **Auto-revive** (`lib/std.lua` new): Phoenix Down first, then Life only at 1 MP. Battle-panel
   checkbox "Auto-revive: on/off", default on, is the routine's only switch — it gates both the
   implicit pre-rules run and a profile's `auto_revive` verb. Persists via the declared `auto_revive`
   setting (default true), never written through read-only `ffxu.settings`.
3. **Default profile**: Malboro → `swap_has:Provoke` then Provoke; Demonolith → Silence Buster before
   physical attacks; Qactuar → Hastega at 3+ first, then Mug. Editor/docs updated; capture swap in BACKLOG.
4. **Live harness fixes** (`SmartAutobattleSelfTest.cs`): settle no longer gates on the unreachable
   `Menus.BattleWindow`/`BattleActive` bits (diag kept); `defaults` waits for a ready held turn before
   pressing Step, and re-presses when the turn moves on.

## Verified (from disk)

- `tools/unity.sh check` → "FFXU compile ok", exit 0 (check3.log).
- Brief EditMode filter on committed tree 22ae33440 (test10) → 516 Passed / 0 Failed / 6 Skipped;
  earlier dedicated run (test9) 9/9 and full suite (full2) 498/0/1. `check-test-filter.py` → ok.
- `tools/unity.sh build linux64` → Succeeded (0 errors) for 22ae33440; resaves restored, tree clean.

## Live verification (x-left, player 22ae33440)

`--devsave=110 --battle=88,0,1 --party=06040200010305ff --mods
--selftest-smart-autobattle=defaults --smart-ab-turns=6` → **PASS** (exit 0, log-scan 0 errors):
actions=6, panel drag verified, JSONL 6 rows. Stills in both looks show "Auto-revive: on" with the new
default rules. JSONL turns 4–6 are rule `auto_revive` Phoenix Down revives (Wakka, Rikku, Auron) — the
live KO revive, member back up. The earlier Garuda/devsave-7 turnready stall did not reproduce on this
battle (seq=1 ready immediately); no-mod-vs-mod frame rates were identical, ruling a mod stall out there.

## Notes for the lead

- `swap_has:` does not guess unseen non-Steal/Mug abilities (host caps only steal/mug); native general
  caps = class fix, noted in std.lua.
- B524 bumps mod.toml api 48→51 (disjoint main.lua lines); mine keeps 48. Reconcile at combined land.
- Panel refresh: clicks and once-per-battle events draw synchronously; only override_vanilla defers.

## Evidence

`.scratch/smart-autobattle-2/`: test9/test10/full2 logs+XMLs, check3.log, build3.log, live3/ (JSONL trace
+ stills, never committed as game files), x-left player logs. Run folders cleaned on both boxes.
