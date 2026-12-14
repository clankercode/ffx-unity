# Owner feedback on the boss bars (2026-12-14 15:1x): fix, polish, then compare

The owner tried the rebuilt boss bars (gallery http://xsm:10435/ffxu/boss-bars/index.html) and wants these fixed
before landing. The reference is the ff33 Fahrenheit mod in /data/projects/ffx-bossbars (read-only; MIT, ours to
port). Read its spec, not just its screenshots:
- `src/Xertrov.BossBars/Shared/HpHerald.Pure.cs` header: epithet Cinzel 700 15.6 px, letter-spacing 5 (crimson on the
  last form); name Cinzel 700 36 px, letter-spacing 3.6, silver gradient top to bottom; numbers Barlow Semi Condensed
  700 21 / 600 15; rules gold fading out; blade y 77..93. Colours: `HpBars.Pure.cs`, `HpHerald.Pure.cs`.
- Fiend plates: `FiendBars.Pure.cs`, `Game/BarRenderer.FiendBars.cs` (Cinzel names, Ink theme, sizes `FIEND_NAME_PX`).
- Glass: `HpGlass.Pure.cs` (blur width 8 px at 1080p, darkening wash, optional boss tint, frost sheen).
- Its own screenshots (game-derived, local only, never in git): `/data/projects/ffx-bossbars/site/img/*.webp`
  (yojimbo-bar, yunalesca-chip, yunalesca-final, seymour-flux, fiends-mihen, fiends-crowd, bfa-tiers, hero).

## Fix

1. **Name and epithet text too thin.** Make them as heavy as the mod's and copy its colouring per element (silver
   gradient name, gold epithet, crimson on the final form, numbers' weights and colours). On Yunalesca the crossbar
   of the "A" isn't visible at all: find why (font weight, the SDF/atlas size, the gradient or outline cutting it,
   letter clipping) and fix the cause for every glyph, not just "A".
2. **The orange damage chip is drawn outside the bar.** On a hit, the orange part sticks out past the bar's right
   end and below it (picture: `.scratch/boss-bars/owner-feedback/chip-outside-bar.png`, Geneaux "2,911 / 3,000").
   The chip, sparks and every fill must stay clipped to the blade shape (points included) at every scale and aspect.
3. **Fiend plates:** wrong font and less readable than the mod's. Match the mod's fiend plate fonts, sizes, weights,
   colours and contrast (Ink theme) so they read as well as the mod's on a bright background (Mi'ihen, Kilika).
4. **Glass:** the bar's empty part must be the semi-transparent frosted glass with the blur behind it, as the mod's
   (and B320's own setting promises). Check it shows in both looks and at every scale, and on fiend plates if the
   mod has it there.
5. Then a **polish pass** over everything the owner will see: anything else missing or wrong compared with the mod
   (spacing, rules/curls, gems, numbers' alignment, Overdrive blade, floats). List what you changed.

## Comparison (needed for the owner)

Take matched stills FFXU vs the mod for the same bosses/scenes where you can: Yunalesca (all forms incl. final),
Yojimbo or another titled boss with an Overdrive gauge, Seymour Flux, a Geneaux hit (the chip), Mi'ihen fiends and a
crowd. Put them in `.scratch/boss-bars/compare/` as `<scene>-ffxu.png` next to the mod's picture name in
`.scratch/boss-bars/compare/INDEX.md` (one line per pair: scene, ffxu file, mod file, what differs still). The lead
builds the served gallery from that. Also crop-zoom the name text (the "A") and the chip at 3x.

Commit each step (never the pictures), update STATE.md, and finish with REVIEW.md as before (verdict on the final
head). Tests for the clip rule (chip/sparks inside the blade) and for the text style table.
