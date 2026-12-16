# FFXU application icon: source

Original art, drawn entirely by these scripts. No fonts, no traced or extracted game art.
The "Prism" tails with plain lettering (owner's pick, 2026-12-16).

Re-render: `./render.sh` (needs python3 with numpy and Pillow, `rsvg-convert`, ImageMagick). It works in `./out`
and writes:

- `opt-prism-1024.png`: the master, copied to `Assets/FFXU/Branding/FFXUIcon.png`.
- `opt-prism-small-1024.png`: the master for 48 px and below (softer sea, lighter glow), copied to
  `Assets/FFXU/Branding/FFXUIconSmall.png` (used for the Standalone 48/32/16 icon slots).
- `opt-prism-{512..16}.png`: Lanczos downscales for review.

Files:

- `compose9.py`: entry point. `CHOICES['prism']` = Billow current + Prism solo tails; renders the sky, lights,
  reflection, wordmark overlay and alpha, normal and small variants.
- `compose.py`: shared helpers (rsvg rasterising, sRGB, keep-out mask).
- `scene.py`: night-sea backdrop, stars, waves. `render(seed=26061)` creates `sky.npz` (29 MB, generated on first
  run, not committed).
- `drift.py`: the glowing currents and tails.
- `wordmark.py`, `glyphs.py`: the frame and the hand-built F, X, U letterforms as plain SVG paths.
