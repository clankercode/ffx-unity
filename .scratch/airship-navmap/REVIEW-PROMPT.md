# Review and fix B380 airship-navmap (Opus, high)

You own the independent review of lane B380 in `/data/projects/ffx-unity-wt/airship-navmap` (branch
`lane/airship-navmap`). The implementer reported `ready 89057625f`; its report is `.scratch/airship-navmap/REPORT.md`
(pictures in `pics/`, timing logs beside it); the brief is `docs/lanes/briefs/B380-airship-navmap.md`. The diff is
`git diff ffxu-dev...HEAD` (15 files: `ClassicLayer.shader`, `ClassicSurface.hlsl`, `ClassicMaterials`, `ClassicPost`,
`MapLayers`, `MessageView`, native `orbit_camera.rs` (new), `lib.rs`, `game.rs`, `msg_skip.rs`,
`AirshipLanguageSelfTest`, docs, tests).

The lane's three fixes: (1) 2D-room UI prerender overlays now draw in their own pass after the 3D effects (clouds no
longer cover the NavMap's buttons), and above 16:9 a left-sidebar overlay docks to the left edge while centred parts
stay centred, and single-layer full-screen overlays fill the width; (2) a native hook detects ambient polar camera
orbit loops in event scripts and keeps them at ×1 angular speed above ×1; (3) the voice-end hold no longer treats a
borderless HUD label or a window open long before the voice as dialogue, removing a 2.5-3.5 s dead wait after Cid's
line at ×3.

## Do

1. Merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **The overlay pass, every 2D room.** The census lists 27 overlay rooms (1 left-sidebar, 14 centred route maps,
   6 full-screen single layers, 6 untouched). Check that moving UI overlays after the effects passes is right for the
   route maps and full-screen ones too (an effect that should draw over the overlay in the game, e.g. a fade, a flash,
   a cursor sparkle: say what the game's order is, from the code they cite), and that the screen fade still covers
   the overlay. Check the docking heuristic (`IsLeftSidebarLayer`, `pxMin < 150`) can't move a layer it shouldn't in
   another room or language (`hiku21..hiku30` localised copies). Classic and Remastered; 4:3, 16:9, 21:9, 32:9.
3. **The orbit hook.** It scales a camera lane's progress around `MsCameraProcess`: check it never writes the game's
   memory at ×1, can't leave a lane scaled after the orbit ends, a room change, a battle, a save/load or a speed
   change mid-orbit, and that its census (9 events + copies, 0 monster scripts) is right; blitzball and `hiku0800`/
   `lchb0806` orbits are covered too, so check one of them live if a developer save reaches it. The sweep and the
   B27/B43/B170 speed rules still hold (no other camera moved at ×1).
4. **The voice hold.** `borderless_label` and `MAX_PRE_VOICE_TICKS = 30`: no real voiced line loses its hold (the
   census says 0 of 7,513; spot-check `znkd1000` w1/w3, which the census names), and 30 ticks is right at ×2/×3.
5. **Tests fail first** on ffxu-dev's code (revert runtime files in a scratch commit, run, restore): EditMode and
   native.
6. **Pictures.** Look at the lane's 8 pictures and take your own at 32:9 and one route-map room (e.g. `luca06` or
   `mcfr00`) in both looks, before and after if you can; look at them yourself.
7. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test` (orbit_camera, msg_skip, and the crate's full test run);
  `tools/native.sh build linux` + `install-unity linux`.
- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "MapLayers|RoomAspect|MessageView|MessagePages|LocalizedAssets|ClassicPost|Airship"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-navmap-review`, developer saves only (devsave 108 reaches
  the NavMap).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-navmap-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/airship-navmap/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f` for
REVIEW.md only, then commit it), then stop. Clean your run folders on both boxes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any owner save; never
  load or copy an owner report's saves.
- Long jobs run in the background; wait on their exact PID and keep working. Don't end your turn while jobs run.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Players only via `tools/xleft.sh`; `--exclusive` (windowed runs only) at most 300 s.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
