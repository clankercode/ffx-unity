ready a0ad4a895

B466 — Field Tools docks opposite the arrow and uses the held map’s easing, glass and capture. `~`/Y toggles it; Esc/B or × dismisses it. Drag to teleport starts off and persists this session. Place player aims with arrows, D-pad or stick; Enter/A drops. Copy position and Copy room ID only set clipboard text. BuildFlavor.IsDev gates input, hint and replay; IsDevBuild guards the managed placement call. Launcher/F12 unchanged.

The map requires field control, pause and no competing UI/movie/load. Its camera ray takes the nearest walkable surface without pulling misses across edges. At the parked game boundary ffxu_map_place rechecks B66’s live gate (battle, control, menus, events, dialogue, pending jump), room and player. It verifies the live scaled triangle, switch kind and containment and calculates height. Ch_SetPos3 updates POS, POS_NEXT and F_POS_SET; restore PNUM and CHR_TRIANGLE_WORD. No camera, follower or save writes. Normal triggers can fire on resume.

Red first: missing MapDev (CS0103: routing, reversal, disabled lift, slope and three refusals), missing place (E0425: scaled slope, actor copies, triangle, blocked/invalid inputs). Native clippy/build/install-unity/test passed (core 880/0/2 ignored, importer 72/0, integrations passed). Unity compile OK, Linux build succeeded; brief EditMode XML 336 passed, 0 failed, 3 skipped. Privacy and diff checks clean.

x-left --selftest-minimap-dev PASS: devsave 52 Agency (1280×720, triangle 73) and 7 Beach (1920×1080, triangle 797). Resumed actors matched (-10.61,0,-45.91) and (-103.25,0.47,-275.31) in Unity space after rejected second drops. Switch survived reopening. Promontory 10 also passed.

Inspected room52/room7.mp4 via decoded sheets and stills (ffprobe 60 fps, 300 frames each, zero skipped). PNG suffixes: 0022 sliding in right/left respectively, 0045 off, 0130 mint ghost/coordinates, 0153 moved, 0223 coral miss, 0247 refusal, 0275 retreat, 0296 map alone. Retakes clear the booster toast.

90-frame idle MapView.Tick means closed/open: Agency 294.52/304.95 µs, Beach 382.23/401.04 µs; all 0 B after 304 B warmup. No drawer tick on minimap; closed map tools only check input/state. Excludes GPU/layout. Remote cleaned.

Owner check: M then ~, try orbit with switch off, enable and drag the gold arrow. Hold Shift/LB for fine movement, cancel with Esc/right-click, try empty space, then drop on floor. Close only tools, reopen, then resume and walk. Follow-up: physical controller, clipboard and camera/follower feel not live-tested.
