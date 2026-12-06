# Lane B88 `sky-toggle`: a developer toggle that hides the sky (small task)

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- how the room's sky is drawn: map instances with `m_DObjKind == 1` (sky domes, `ClassicMaterials.EffectiveRenderOrder`,
  render queue 2600..3099), scrolling sky layers in `MapLayers.cs`, the camera's clear colour from the game's look
  (`StateView3D.cs` near `_camera.backgroundColor`), and any Remastered sky (`Runtime/Look/`);
- the developer views: `Debug/StateOverlay.cs` (F12 panel toggles), `Debug/Launcher/` (`~` launcher),
  `Debug/TestHelper/`, and `FfxuKeys.cs` (key binds, reserved keys) and `docs/dev-tools.md`.

Write in English. One commit (or more).

## The task (owner, 2026-12-06)

> "We could just get a subagent to add this now as a developer option toggle. It'd make it easy and i could use it too
> which might help. So not just review-only."

The owner was looking at the Besaid waterfall before/after pictures: with the sky behind the falls, the water is hard
to see. They want a developer toggle that stops drawing the sky, for pictures and for their own use while playing.

- **Sky off:** the room's sky (sky domes and sky layers) isn't drawn; the camera clears to a flat colour instead (a
  neutral dark grey, so pale water still reads; say what you chose). Everything else draws as normal: the room, its
  water, effects, characters, the falls. Works in the field and in battle, in both looks, and switches live (no room
  reload). Off by default and not saved between runs unless the other developer toggles are saved (follow theirs).
- **Where:** a toggle in the F12 developer panel (beside the other toggles), and a command-line flag for pictures
  (`--no-sky`). A key bind only if there is a free developer key; don't take a reserved one.
- **Find the sky by what the game marks as sky**, not by room names: say which maps' skies it catches (Besaid
  `bsil05`, a battle on Besaid, Zanarkand's domes in the opening, Luca or the Thunder Plains if a developer save
  reaches them) and whether anything that isn't sky disappears (check a room where the sky and the scenery share a
  draw, if any).

## Checks (small task: quick check only)

- `tools/unity.sh check`, `tools/unity.sh test` (an EditMode test for what counts as sky, and the flag parse).
- One live picture with the sky on and one with it off: Besaid's falls in the field (developer save 11, `bsil05`) and
  in battle (developer save 7, `--battle=8,0,4`), x-left windowed or x-boss hidden. No sweep, no clip, no review round.

## When done

Write `.scratch/sky-toggle/REPORT.md` in the worktree, first line `ready <sha>`: what counts as sky and how it's
hidden, where the toggle is, the pictures (paths), the EditMode totals. Commit it with `git add -f` as the last
commit, and stop.
