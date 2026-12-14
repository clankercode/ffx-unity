# B340 final-form-blur: the FINAL FORM watermark as blurry as the reference, and a wider-spaced subtitle

Owner (2026-12-14): "for bossbars, "FINAL FORM" in the bg behind multiphase bosses should be much blurrier than the
latest http://xsm:10435/ffxu/boss-bars/index.html shows for yunalesca. should be like the ff33/fahrenheit version."
Owner (2026-12-14, same lane): "also increase kerning on the subtitle. letters are too close together."
Small change. Starts after B338 bossbar-kill-overkill has landed (it rewrites the same `PlaceLabel` code).

## What we know

- The mod asks for it in `unity/FFXUnity/Assets/StreamingAssets/mods/boss-bars/main.lua` (`boss_watermark`:
  Cinzel 54, letter spacing 14, crimson, `watermark = true`, opacity 0.28 on the final form).
- The host draws it in `Runtime/Modding/ModHudView.cs` `PlaceLabel`: a back "stroke" label with a text shadow
  (`blurRadius = max(8, size*0.22)`) and a front full-weight fill label. The crisp front label keeps the letters sharp.
- The reference is the owner's PC mod (read-only) `/data/projects/ffx-bossbars/src/Xertrov.BossBars/Shared/Game/
  BarRenderer.HpBars.cs` `watermark()` (about line 1577). It draws no crisp copy: 17 copies of the word in crimson,
  one at the centre at alpha 0.10 and 8 on each of two rings (radius 2.2 and 4.4 design px × scale) at alpha 0.045.
  Each is multiplied by the fade-in (`smooth((pt - STRIKE_AT) / 600)` on the transition). The sizes come from
  `HpHerald.Pure.cs` (`WATERMARK_PX 54`, `WATERMARK_LS 14`, `WATERMARK_BASE 64`).

## Do

1. Make the watermark match the reference: soft all over, no sharp front fill, the same overall density (compare by
   eye and by a crop's mean and peak alpha against a reference render with the same text, size and scale). Use a cheap way that suits
   UI Toolkit, for example one stacked-copy pass or a blurred shadow-only label. Don't add 17 live labels if one
   label with the right shadow gets the same look.
2. Keep the fade-in on the transition, Classic and Remastered alike, and keep the OVERKILL halo (B338's `haloRadius`
   path) unchanged.
3. **Subtitle letter spacing.** The epithet under the boss name (`boss_epithet` in `main.lua`: Cinzel 15.6,
   `letter_spacing = 5`, the same numbers as the reference's `HpHerald.EPITHET_PX/EPITHET_LS`) reads too tight.
   First check how the host turns `letter_spacing` into UI Toolkit `letterSpacing` (units, scale, the shrink-to-fit
   `epithet_draw_scale`) and whether the gaps match the reference's pixels at the same scale; fix any unit loss in the
   host. Then widen the subtitle further so the letters clearly breathe (start near 1.5× the reference gap). It must
   still fit the plate on long epithets, and the burn/strike transition must still line up letter by letter.
4. No per-frame allocations (`AllocCounter`); cost flat.

## Tests

- EditMode: the watermark's style has no crisp fill layer and its blur matches the reference's radii (fails before);
  the subtitle's drawn letter gap at a fixed scale is the new value, and a long epithet still fits its plate.
- Live: Yunalesca's final form (`BossBarsSelfTest` multi-form progression, developer saves / `--battle=...`), before
  and after, both looks; pictures in `.scratch/` (never in git). Lead updates the boss-bars gallery.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BossBar|Modding|HudAnim"`.

## Report

Write `.scratch/final-form-blur/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; what changed (watermark and subtitle spacing), before/after
pictures, tests; an owner-check line ("try in build NNN: …"). Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first.
- Work only in `/data/projects/ffx-unity-wt/final-form-blur`. Never edit the main tree or `/data/projects/ffx-bossbars`,
  never push, never run `tools/wt.sh land`.
- Players only through `tools/xleft.sh` with `--host x-left` and `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/final-form-blur`;
  developer saves only; windowed; clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
- Long jobs run in the background; wait on their exact PID. Never end your turn to wait.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
