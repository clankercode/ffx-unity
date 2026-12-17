ready 43abbfde5

B535 capture-region-rooms: Captures here keys by the game's own encounter lookup, and the Arena
window's Regions tab opens on the room's region.

Cause: old code passed World.Map (event map, g_SaveData+0) keyed to EditorFieldsList's battle
numbers. mcfr02: event 242 -> no field, hidden. mcfr04: event 221 -> wrong field kino01. The
game rolls encounters by g_SaveData+4 (jump map). Landed B506 now keys the region read by jump
map (MapFields, level-name stand-in before control, one worker read per room); towns/boss/no-
encounter rooms settle known+empty. This lane dedupes to B506's single keying (ArenaRegion.cs
== ffxu-dev, own tracker removed), keeps its census tests on the keyed reader, and retargets
the live region legs to B506's arena-helper window.

Census (btl.bin): 96 fields, 54 random-encounter, 54 distinct battle maps; 45 roll-capable + 9
boss-only hiding. mcfr00/01/02 (310/311/312) share block 34; mcfr03 (313) rate-0 hidden; mcfr04
has no field, jump 312 -> mcfr02's field; maca01 no field, hidden. Table: census-table.md.

Follow: window.lua follows the room until the player picks a card this visit — the room's region
opens picked and unfolded (fiends + captures, zero clicks), follows room changes, a pick ends
following, and closing/reopening the window restarts it. Counter is NOT auto-enabled; fresh
settings keep window and counter off, as the old Region window was. Zero-click is for everyone.

Tests (fail-first red on unpatched window.lua, then green): ModdingTests|AllocationWindows-
RuleTests|UiOrderTests = 352 total, 351 passed, 0 skipped, 1 failed (TasksGoWithTheirMod GC-leak
flake; passed the previous run; census ran with FFX_GAME_DIR + rebuilt plugin). New follow test
incl. reopen reset. unity check ok; Linux64 built, synced to x-boss.

Live (x-boss hidden, devsaves, --selftest-capture-helper):
- region dev54 mcfr00 PASS: Arena window opened on Macalania, 10 fiends listed, no click;
  setting off hid it, on restored identical items; no update/frame handler. Still live2/.
- region-hidden dev80 mcfr11 PASS: map 183 known, jump 0, area 0, no rows, nothing picked.
(region-hidden on an encounter room correctly shows that room's region instead.)

Owner check: enable the Arena window (Settings > Mods > arena-helper), walk Macalania Woods
mcfr01 -> mcfr04: Regions opens on Macalania with 10 fiends listed in mcfr01, mcfr02, mcfr04;
nothing picked in mcfr03 (no encounters) or the agency. Capture-helper Region-window players
get the Arena window on by one-time migration; a manual pick sticks until close/reopen.

Follow-ups (not this lane): EnemyEditorView LiveMapId same event-map key; window scrolls at
minimum height when unfolded (pre-existing B506 layout).
