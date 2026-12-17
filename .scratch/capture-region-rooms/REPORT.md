ready 049fcba72

B535 capture-region-rooms: Captures here now keys by the game's own encounter lookup.

Cause (numbers): old code passed World.Map (event map, g_SaveData+0) to EditorFieldsList,
which matches btl.bin battle-map numbers. mcfr02: event 242 -> no field (hidden). mcfr04:
event 221 -> wrong field kino01 (monsters 6,24,44,60,79,214). The game rolls encounters by
g_SaveData+4 (jump map), already exposed natively (EncounterMaps). Fix: ModRuntime reads it
once per room at PlayerControl (MapPrefetch gate); tracker reads that map once on the worker
thread; no jump field -> settles known+empty, so towns/boss/no-encounter rooms stay hidden.

Census from btl.bin: 96 fields, 54 random-encounter, 54 distinct battle maps, 0 multi-field
maps, every random field has monsters. Sampled rooms (full table in census-table.md):

| room | event map | battle map | monsters | got before | got after (live) |
|---|---|---|---|---|---|
| mcfr02 | 242 | 312 | 3,26,33,81,87,217 | none (hidden) | mcfr00 stand-in: 10 fiends PASS |
| mcfr04 | 221 | 312* | 3,26,33,81,87,217 | kino01 wrong | mcfr00 stand-in: 10 fiends PASS |
| mihn00 | 95 | 210 | 1,10,35,55,78,193 | unknown | 8 fiends PASS |
| kami00 | 140 | 300 | 7,25,36,61,80,209 | unknown | 8 fiends PASS |

* mcfr00/01/02 (310/311/312) share block 34; no devsave lands in mcfr01/02/04, so nearest
Macalania devsave 54 -> mcfr00 stands in, per brief. Census test
Api41EveryFieldResolvesByItsBattleMapWhenTheGameIsThere checks every field by battle map
when the game folder is present (skipped without it).

Tests (fail-first confirmed): ModdingTests|AllocationWindowsRuleTests|UiOrderTests = 317 passed,
0 failed, 1 inconclusive (Api4ReadsAreChargedAndApi3DoesNotSeeThem, pre-existing timing).
unity check: FFXU compile ok / CHECK_OK. Linux64 build Succeeded, synced to x-boss.

Live x-boss hidden, devsaves only, region=on self-test:
- 54 mcfr00 (event 110, jump 310): 'Captures here' lists 10 fiends - PASS
- 32 mihn00 (95, jump 210): 8 fiends - PASS
- 51 kami00 (140, jump 300): 8 fiends - PASS
- 58 mcyt06 (80, jump 345, rate-0 field): known, area 0, rows [] - hidden, correct
- 80 mcfr11 (183, jump 0): region-hidden PASS, known area 0, window closed
PASS lines also verified: window hid with setting off, returned same rows, no update handler.

Stills (.scratch/capture-region-rooms/live/, uncommitted): mcfr00-region.png, mihn00-region.png,
kami00-region.png, mcfr11-hidden.png.

Follow-ups (not this lane): EnemyEditorView LiveMapId uses same wrong event-map key; mcfr03
(map 313) is rate-0, hidden by design.
