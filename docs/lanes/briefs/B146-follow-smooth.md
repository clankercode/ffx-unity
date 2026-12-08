# B146 follow-smooth: screen labels follow the drawn models smoothly

Owner bug report (2026-12-08 17:20, build 090, Thunder Plains `kami00_a` battle, Buer and Kusariqqu, Remastered,
90 fps cap, game speed 2×): "The health bars for Buer and Kusariqqu move with the model. Are their positions only
updated at 30fps? Buer's label particularly looks like it updates position slower than 90fps." A read-only copy of
the report is `/data/projects/ffx-unity/.scratch/owner-2026-12-08/reports/2026-12-08_1720_kami00_a/` (`report.md`,
`snapshot.txt`; its `last-save` is the owner's: don't load it).

## What is known

- The HP labels are the bundled `encounters` Lua mod (`StreamingAssets/mods/encounters/main.lua`, about line 57):
  one `ffxu.ui.window` per revealed enemy with `follow = b.index`.
- `ModWindows.Follow` (`Modding/ModWindows.cs:429`) moves each follow window every frame to the battler's screen
  point. `ModRuntime.Screen2` (`Modding/ModRuntime.cs:452`) computes that point every frame, but from the head
  point in the battle readback (`BattleData.Shared.View` → `BattleModel` `HeadX/Y/Z`, read once per game update),
  or `StateView3D.BodyPoint(actor) + 14 up` (the game position). Both change once per game update (30 per second at
  1×, faster at 2× but still stepped), while the camera and the models are drawn blended between updates
  (`GameStateView.Alpha`, B27 `game-frames`, B36 `smooth-3d`). So the label lags and steps against its model.
- Other screen elements that follow 3D points, to check for the same fault: damage numbers and pops
  (`UI/BattleHudView.cs` `Place`/`PlaceNumber`, from renderer bounds), the menu hands
  (`UI/BattleMenuView.cs` about line 1381, `hand.Point`), Sensor/Scan labels (`UI/Battle/SensorView.cs`), the
  target outlines, 3D drops (B107), field name tags or markers if any, the map/minimap markers.

## Do

1. **Measure.** A self-test or bench in a battle with moving monsters (devsave + `--battle=F,G,N`, a flying monster
   such as Buer if one is reachable, or any monster that moves on attack) at 90 and 144 fps, ×1 and ×2: per frame,
   the follow window's screen point versus the drawn model's projected head (from the drawn bones), in pixels;
   mean and max error, and how many frames the label holds still while the model moves.
2. **Fix the class.** Give one shared "where this battler is drawn" point (drawn bones or blended pose, at the same
   alpha the models use) and put every follower on it: Lua follow windows, damage numbers, hands, sensor labels and
   anything else from the list that steps. Keep the game's head point as the fallback before a model is drawn.
   Lua: `ffxu.state.battlers[i].x/y` should report the same smooth point (API docs in `docs/` say what it means).
3. **Prove it.** Error before/after (target: within a pixel or two of the drawn head, no held frames); a short 60 fps
   clip before/after on x-left (copied under `.scratch/follow-smooth/`, never in the repo); cost (main thread work,
   render, GPU: mean, p95/p99, battle with 3 labels); `tools/unity.sh check`,
   `tools/unity.sh test EditMode "Modding|BattleHud|BattleMenu|Sensor"` (plus filters for code you touch; full
   suite once if you change `StateView3D`); the sweep (7 15 27) stays exact.

## When done

`.scratch/follow-smooth/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): the cause, which followers
stepped, the fix, error and cost before/after, clips, files changed, tests run.
