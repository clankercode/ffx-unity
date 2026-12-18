blocked 230487acf

# B523 smart-autobattle-2 — report

Base 6294420ed; ffxu-dev merged at 230487acf (BACKLOG only).

## What was built

1. **Budget-stop class fixed** (`lib/rules.lua`, `main.lua`): `when` terms compiled/cached;
   per-turn command maps, enemy aggregates, KO list built once; decide/redraw sliced (3/12/8);
   panel rebuilds off heavy click paths. Worst case (120 rules, 8 enemies, 40 commands) in budget, <50 ms.
2. **Auto-revive** (`lib/std.lua` new): Phoenix Down first, then Life only at 1 MP. Battle-panel
   checkbox "Auto-revive: on/off", default on, is the routine's only switch — it gates both the
   implicit pre-rules run and a profile's `auto_revive` verb. Persists via the declared `auto_revive`
   setting (default true).
3. **Default profile**: Malboro → `swap_has:Provoke` then Provoke; Demonolith → Silence Buster before
   physical attacks; Qactuar → Hastega at 3+ first, then Mug. Editor/docs updated; capture swap in BACKLOG.

## Verified (from disk)

- `tools/unity.sh check` → "FFXU compile ok", exit 0 (check3.log).
- Brief EditMode filter (test9) → 9/9 Passed; full suite (full2) → 499 total / 498 Passed /
  0 Failed / 1 Skipped (pre-existing). XMLs kept.
- `tools/check-test-filter.py` on the committed tree → ok.
- `tools/unity.sh build linux64` → Succeeded (0 errors); resaves restored, tree clean.

## Live verification — NOT obtained (why "blocked")

Four hidden x-boss runs (synced 230487acf, `--mute --mods --devsave=7
--selftest-smart-autobattle=defaults`): run1 without `--mods` hit the 120 s limit mid-battle (vanilla
battle fine); runs 2–4 (`--mods`, battles 88,0,12 then 8,0,4, 240–300 s limits, 280 s self-test
deadline) all: "FAIL — timed out waiting for battle settle". The mod loads cleanly ("10 of 20
running", keys bound, log-scan 0 errors) and run 2's battle loaded, but the first command window
never completed under load ~13 — the known slow-box self-test class (B128/B135), not a mod stop.
**Missing: live checkbox stills and a live KO revive** (EditMode covers both, `B523AutoRevive*`).
Lead: rerun on a quiet box, or accept EditMode coverage.

## Notes for the lead

- `swap_has:` does not guess unseen non-Steal/Mug abilities (host caps only steal/mug).
  Native general caps = class fix; in std.lua.
- B524 bumps mod.toml api 48→51 (disjoint main.lua lines); mine keeps 48. Reconcile at land.
- Panel refresh: clicks and once-per-battle events draw synchronously; only the override_vanilla
  setting change defers to a task.

## Evidence

`.scratch/smart-autobattle-2/`: test9/full2 logs+XMLs, check3.log, build.log, live/run1–4.log.
Run folders cleaned. Commits a9e96249f…5ddfd5543 + merge 230487acf.
