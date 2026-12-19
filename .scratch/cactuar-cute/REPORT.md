ready 1842abb77

# B560 cactuar-cute: report

## Research (nothing copied or traced; all art is drawn by code)
- https://en.wikipedia.org/wiki/Cactuar: a haniwa-like face, three yellow quills, a head-on stride with 90° limbs.
- https://hobby-genki.com/en/final-fantasy/88094-final-fantasy-cactuar-plush-reissue-4988601325936.html,
  https://www.amazon.com/Square-Enix-Fantasy-Cactuar-Stuffed/dp/B01BHQRS1O: plush with a round body and stubby limbs.
- Chibi: https://www.redbubble.com/i/sticker/Cactuar-Chibi-by-artmonbynaro/52180685.EJUG5,
  https://www.deviantart.com/lcibos/art/SD-Cactuar-from-FFXII-color-48636648. Cute = big low eyes, blush, round body.

## Variants (`AutosaveCactuarSprite.Look`, all front-facing)
- **Sprint**: B555's original look, kept for comparison.
- **Button**: a ball body; big low eyes with a teal lens and two glints; blush; an "o" mouth; yellow quills; chunky 90° limbs.
- **Plush**: a pear-shaped body with a belly patch, a soft pale palette and thick limbs.
- **Haniwa**: a taller body with faint ribs and an oblong mouth.

All four keep the two-pose sprint, and joint normals now blend across each joint.

## Pick: Button (`Shipped = Look.Button`)
I compared all four at real size (64×51 px: the owner's 2629×1356 screen at 85% UI) and at 4×.
- **Button** is the cutest at real size: the glints, blush and quills survive the mips.
- **Plush** washes out on sand.
- **Haniwa** reads as stern.
- **Sprint**: the eyes vanish at real size.

## Page
http://x-boss:10435/ffxu/cactuar-cute/index.html: compare viewer, stills, 60 fps clips per look, lockstep clip, live in-game clip.

## Indicator rules kept
- The sheet is the same: 10 frames of 160×128, 15 fps, 3 mips, trilinear.
- It is drawn once on a worker, with zero per-frame work, and scales with the UI.
- AutosaveChocobo.cs unchanged; stays C# (worker-built texture).

## Tests
- Design harness: all 4 looks pass the sheet thresholds.
- `check-test-filter.py`: ok.
- `tools/unity.sh check` on x-left: FFXU compile ok.
- EditMode `AutosaveChocobo|Autosave|AllocationWindowsRuleTests|UiOrderTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard`:
  - On x-left, Unity crashed (SIGSEGV) in `SettingsChoiceGroupsTests` SetUp, at `Screen.GetDisplayLayout`. This is a native crash of the headless remote editor, not this lane's code.
  - Locally: **80/80 passed**.
- `build linux64` on x-left: Succeeded (0 errors), and the player came home. unity.sh still exits 1: B556's `remote_fetch_player` ends on `[[ -n $old ]] && rm`, which fails when there was no earlier player.
- Live hidden run on x-left: devsave 82, warp to bika02, `--look=classic`, `--mute`. Self-test PASS, 153 frames at 1920×1080. The Button cactuar is clear in the corner.

## Notes
- Tests iterate `AutosaveCactuarSprite.Looks`, so a new look needs no new test case.
- The two B556 problems were sent to the lead.
