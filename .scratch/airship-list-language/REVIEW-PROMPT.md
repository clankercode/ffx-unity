You are the independent reviewer (and fixer) for lane B329 airship-list-language (URGENT owner bug) in
/data/projects/ffx-unity-wt/airship-list-language (branch lane/airship-list-language, report 69e6743fe, ready
f4c977c32). Work only in this worktree. Keep it quick and focused: the owner is waiting on this fix.

Read first: docs/lanes/RULES.md, /data/projects/ffx-unity/.scratch/crash-continue.md, the brief
docs/lanes/briefs/B329-airship-list-language.md and .scratch/airship-list-language/REPORT.md.
Diff: `git diff ffxu-dev...HEAD` (15 files, ~980 lines: LocalizedAssets.cs, StateView3D.cs, MapPrefetch.cs,
ItemIcons.cs, HelpDiagramCache.cs, Overdrive Slots*, AirshipLanguageSelfTest.cs, LocalizedAssetsTests.cs).

What the lane claims: the game swaps hiku21 for hiku21..hiku30 by language in graphicFieldMapLoad; FFXU always
loaded hiku21 (Japanese). It now resolves the room's asset folder by World.Language while keeping the logical map
level, and fixes the same class in menu icons, help diagrams and Overdrive slot textures.

Review hard, then fix what you find (commit each fix):
1. Correctness against the game: the language -> room table (check it in upstream/ffx-rust h3_glue15.rs and the
   game's data, read-only); "the game's default" resolves to what the game uses; a language with no folder falls
   back sanely; logical MapLevel stays hiku21 everywhere else (room graph, warps, events, saves, bug-report snapshot,
   map names, music, lighting/remaster tables keyed by room name, prefetch caches).
2. Changing the text language while on the airship bridge (or switching Classic/Remastered): stale caches or a mix
   of two languages' layers? Fix or list it.
3. The class: anything else that loads by room folder name (MapLayers, ClassicLibrary, room lighting overrides,
   3D census tables, capture tools) and would now miss hiku22..hiku30 data. ItemIcons/HelpDiagram/Slots: right
   folder per language, no per-frame allocations (AllocCounter), no new allocations in hot paths.
4. Tests: fail-before/pass-after where it matters; add any that are missing.
5. Live on x-left (FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-list-language-review), developer saves only
   (the lane used --devsave=108): the NavMap List in English in both looks; look at the stills yourself.
6. Checks: tools/unity.sh check; tools/unity.sh test EditMode
   "LocalizedAssets|MapLayers|ClassicLayer|Language|Texture|RoomGraph|Overdrive|HelpDiagram|Arena|ItemIcons|SelfTestRetapGuard";
   sweep 7 15 27 stays exact.

Rules: never push, never run tools/wt.sh land, never edit the main tree. Players only via tools/xleft.sh --host x-left
(windowed, --exclusive <= 300 s). Never pgrep -f/pkill -f/killall. Nothing game-derived in git. Before each commit
restore re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/; git add, python3 -I tools/check-privacy.py,
commit, no attribution. Merge ffxu-dev if it moves. Clean both boxes at the end.

Finish with .scratch/airship-list-language/REVIEW.md: line 1 `land`, `land with follow-ups` or `do not land`;
line 2 `reviewed head <sha>`; findings, fixes (commits), pictures checked, follow-ups. Commit it with `git add -f`,
last, and stop.
