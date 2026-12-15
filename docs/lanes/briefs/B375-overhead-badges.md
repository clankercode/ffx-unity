# B375 overhead-badges: one place for over-head battle badges, and the Doom counter

Owner reports 2026-12-15 00:23, 00:25 and 00:30, build 183, Remastered, Calm Lands battles (`nagi00_a`). Read only
the text and screenshots in `/data/projects/ffx-unity/.scratch/owner-2026-12-15/reports/2026-12-15_0023_nagi00_a/`,
`..._0025_nagi00_a/` and `..._0030_nagi00_a/`. Never load or copy a report's saves.

1. **00:23:** the Ronso icon (behind the enemy name, in front of the capture count) overlaps the health bars.
2. **00:25:** "something that registers icons and counts": "Captured 7/10" as a compact "C 7/10" badge, the Ronso
   icon in the same row, and the registry places them so nothing overlaps. A shared plugin or native, either works.
3. **00:30:** Doom shows no counter (and no miss/immune either). "make sure that Doom and similar moves show the
   counter", ideally in the same badge row.
4. Task #339 also notes the over-head bars shake; they should sit still.

## What is known

- Over-head things today: boss-bars (`StreamingAssets/mods/boss-bars`, Lua API 14), capture-helper (API 13),
  ronso-hint (API 10), each placing its own text; mods can't depend on each other yet. Statuses:
  `Runtime/UI/Battle/BattleStatuses.cs` (bit 39 Doom). The game keeps the Doom count per battler; find it.

## Do

1. A badge registry in the mod host (C#, exposed to Lua, next API version): a mod registers a badge for a battler
   (icon or short text such as "C 7/10", priority, colour); the host lays every battler's badges out in one row
   above its bar, never over a bar, a name or another badge, at every UI scale and aspect. Move capture-helper and
   ronso-hint onto it; boss-bars keeps its bar but reserves its space.
2. Doom (and any other counted status the game has: find them in the game's status data) shows its count as a
   built-in badge, from the game's own counter, updated as it ticks; Classic shows what the game shows.
3. Over-head bars and badges sit still: follow a smoothed head anchor, no per-frame jitter (find the cause).
4. No per-frame allocation; cost in a 3-enemy battle before/after.
5. Tests that fail first: layout never overlaps (many badges, narrow screens); Doom badge value = game counter.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BossBars|Modding|Badge|BattleStatus"` (adjust).
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/overhead-badges`, developer saves only: a Calm Lands battle with
  Capture + a Ronso-teachable enemy + Doom cast; both looks; look at the pictures yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/overhead-badges tools/xleft.sh --host x-left sweep 7 15 27` exact.
- `docs/modding.md` documents the new API.

## Not this lane

- New badge content beyond capture, Ronso, Doom/counted statuses; battle rules.
