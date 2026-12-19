ready 1400334ac

# B463b airship-map-design, round 2: the owner's take A, built

The game's 3D world map (room 382) stays; every overlay piece is ours (`Runtime/AirshipMap/Look/`) on the board
seam (seams 1-4 landed by the lead).

## Built (OWNER-PICK-1: take A, glass plates)

- **Glass** (default) and **Minimal**; labels follow the look. Switch: V, pad top button, the chip or the Settings
  row; `--airship-ui=<look>` pins and never saves.
- **Motion**: the view hops and turns to the cursor's place, holds for a hover, flies in on a pick; all eased.
- **Airship** tagged. **Recents**: last 5 (keys 1-5, click) in FFXU's `airship-ui.json`, never the game's save.
- Docs: `Runtime/AirshipMap/README.md` "Look/", `docs/dev-tools.md`.

## Checks (each step `|| { echo STEP FAIL; exit 1; }`)

- `check11.sh` on 1400334ac: `tools/unity.sh check` ok; `tools/unity.sh test EditMode` (13-term filter) 334/334,
  0 failed, 0 skipped; build ok; ui8 `--selftest-airship-ui` PASS at 1920x1080 and 2560x1440 (hover held 3.6
  units; all labels checked on the settled "selected" still).
- `check10.sh` on c948c43c0 (board code unchanged since): board9 `--selftest-airship-ui-board` PASS, both looks:
  24 rows, 6/6 picks asked, 4 pointer picks, Back un-chose, 3 recents, look switched and back, hidden screen
  placed no marks in 1 s.

Red on the way: check8 321/322 (`UiOrderTests` caught `BringToFront`) and ui5 "the click chose row -1" (clicked
mid-hop), fixed in 7af639978; ui7 PASS, but its Minimal "selected" still cut the ship's tag at the top (taken
mid-hop, never label-checked), fixed in 1400334ac.

## Cost over the bare map (cost5 at 7af639978; main work minus waits / render / GPU, ms)

- 1440p hidden, settled: Glass +0.17 (p99 +0.43) / +0.05 / +0.18; Minimal +0.11 (+0.44) / +0.04 / +0.09.
- 1440p moving: Glass +0.84 (+1.69) / +0.09 / +0.07; Minimal +0.74 / +0.10 / +0.05.
- Not re-measured since the hidden-screen fix (which removes hidden per-frame work).

## Gallery

http://x-boss:10435/ffxu/airship-map-3/index.html: Glass vs Minimal, idle/hover/selected, live board, 60 fps clips.

## Review

glm-5.4 high: "fix first", 13 findings; 11 fixed, 2 follow-ups (REVIEW.md, review-findings.md).

## Known / follow-ups

- A hop can turn far places or the ship off screen; their marks hide (review 4: keep in view or edge arrows).
- Untested: the unpinned switch, "The game's", `--airship-ui` never saving; no allocation window (review 8).

## Left in .scratch/airship-map-design/

Prompts, OWNER-PICK-1, REPORT, REVIEW, review-findings, scripts, logs, ui8 + board9 + cost5 (cited; raw clip
frames dropped, clips are in the gallery).
