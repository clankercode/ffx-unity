# B550 macalania-hero-meshes: a few authored hero pieces for Macalania, made in Blender

The owner, on the Macalania redesign gallery (2026-12-18 01:51): "you can also use blender (it's available locally)
and make some hero meshes. use opus xhigh subagents for blender work." This lane runs on Opus at xhigh.

B548 (lake shaders) and B549 (forest plants, light, wood) carry the main look. This lane adds a **few** hero pieces
where a shader can't: large, authored shapes that the game's own art would plausibly have. Fable's review warns that
scattered objects made rounds 1-2 worse and that matching the game's art is the hard part. So: few pieces, big and
deliberate, placed where they compose the shot, never a scatter.

## Read first

- `docs/lanes/briefs/B532-macalania-crystal-look.md`, B548 and B549.
- `.scratch/macalania-crystal-look/fable/REVIEW.md` in the B532 worktree, "What the game's art does" above all.
- The Classic frames (`runs/census-current-r2-<room>/shots/`) and the game's own crystal shards and plants in those
  rooms: your pieces must look like the same artist made them (palette, facet size, painted texture, soft glow).

## Do

1. **Pick 2-4 candidate pieces** from the frames, e.g. a frozen ice arch or upthrust ice slab on the lake's far edge
   (maca02 horizon), a crystal growth wrapped round a forest root (mcfr02), a frozen fall or ice spire. Write why each
   one improves its shot.
2. **Model them in Blender 5** (`/usr/bin/blender`, run headless with Python: `blender -b -P script.py`). Keep the
   generator scripts in the repo (`tools/blender/macalania/`), so the meshes are reproducible. Texture them from our
   own procedural work or by sampling the room's own crystal texture at run time (the game's textures never go in
   git). Export to a format Unity imports (FBX or glTF), modest triangle counts, with LODs if large.
3. **Show them before placing them for good.** Render each piece in the engine at the game camera in its room
   (developer saves, x-left), and put the candidates on a choice gallery at
   `~/served-html/ffxu/macalania-hero-meshes/` (per-shot compare viewer, Classic as reference media, with B548/B549's
   look as the base if it has landed). Run its server with `setsid` on a fixed free port, logging to
   `~/served-html/ffxu/.macalania-hero-meshes-server.log`. Tell the lead the URL; carry on refining while you wait.
4. **Place the picked ones** in data (room, position, rotation, scale), Remastered only, visual only, with the
   near-camera clear zone, and drawn with the same crystal shader family as B548/B549.

## Checks

`tools/unity.sh check`, filtered EditMode, live on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/macalania-hero`,
developer saves only, sweep `7 15 27`, cost in each room you add to, Classic unchanged. The meshes and scripts are
ours: no game data in them, and none in git.

## Owner rule

Visual only: no colliders, walk-mesh, camera-collision, map or game-state change.

## When done

`.scratch/macalania-hero-meshes/REPORT.md`, first line `ready <sha>` or `blocked <sha>`.
