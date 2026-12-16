# B463 airship-world-map: a polished 3D world map for choosing airship destinations (prototypes first)

Owner request, build 206, Remastered. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or copy
a report's saves.

1. `.scratch/owner-2026-12-16f/reports/2026-12-16_1010_hiku21/` (Airship bridge, destination select): "Idea: for the
   destination selection, let's entirely replace the UI and rebuild a beautiful 3d overworld / world map based
   selection. Each of the locations can have a precise coordinate with a diagetic (ish) label. Bonus points if we can
   styalize it with elements of hand drawn maps, or a semi papercraft/cardboard contours style map diarama type thing
   (see ~/src/xpp/arg/yachts/ for a really nice example). You should also come up with a few other options for
   styalization. Show these to me in a /choice-gallery (use xdg-open to open the url for me) before we commit to one.
   After the prototypes, once I've selected one, you can really go to town on it, the expectation is a super polished
   result (place labels should grow/shrink, fade in/out, transition between active/hovered/selected font colors and the
   background font color (which should be less intrusive / attention grabbing). You'll definitely need a
   /visual-review-and-fix and polish rounds."
2. The screenshot in `.scratch/owner-2026-12-16f/reports/2026-12-16_1017_hiku21/` shows today's screen (the game's list
   on the left, its world map on the right, our Airship Destinations window top right).

## What is known

- Today's screen is the game's own menu; B329 (airship list language), B355 (airship unlocks), B380 (airship NavMap),
  B440 (primer NavMap) touched it. The destination list, unlock flags and the selection the game expects are in those
  lanes' code; the airship-helper mod reads `ffxu_map_destinations`.
- `~/src/xpp/arg/yachts/` is the owner's own web project (Vite/TS): read it for the papercraft contour style only.
- B459 fixes the red arrow under the sea on the current screen; don't depend on it.

## Do

Stage 1, prototypes (stop for the owner's pick):
1. 3-5 looks for the map, each a real render of the same island at the same view with the same 3-4 labelled places
   and one hovered/selected state: (a) papercraft contour diorama (stacked cardboard layers, as in yachts),
   (b) hand-drawn parchment map with ink labels, (c) and more of your own (e.g. a stylised low-poly relief with
   glowing route lines, a sea-chart with brass instruments). Labels diegetic-ish (on flags, pins, inked into the
   map).
2. A choice gallery per the `choice-gallery` skill under `~/served-html/ffxu/airship-map-1/` (stills + a short 60 fps
   clip of a hover/select per look), added to `~/served-html/ffxu/galleries.html`. Owner link
   `http://x-boss:10435/ffxu/airship-map-1/index.html`; open it with `xdg-open`. Write `STAGE1-READY.md` and tell the
   lead; wait for the pick.

Stage 2, after the pick: the full screen in FFXU's own UI replacing the game's list (pad, keys and mouse; every
destination incl. locked/unlocked states; the game gets the same selection it would from its own list), labels that
grow/shrink with distance and zoom, fade in/out, eased colour states (idle quieter than hover/active/selected), camera
moves between places. `visual-review-and-fix` rounds until it is polished. Our own art only (it may go public); game
data read at run time only, nothing game-derived in git.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Airship|NavMap|WorldMap|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Pictures and 60 fps clips with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-world-map`, developer saves only (an
  airship save with some and with all destinations). Cost of the open screen (main + GPU, mean + p99).
