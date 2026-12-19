blocked deeed3c43 (draft: Unity checks and the live clip are waiting for B556 x-left Unity runs; memory here stays under 10 GB)

# B560 cactuar-cute: report

## Research (nothing copied or traced; all art is drawn by code)
- https://en.wikipedia.org/wiki/Cactuar: haniwa-like face (two dot eyes + oblong mouth), three yellow quills,
  posed head-on mid-stride with limbs bent at 90°.
- https://hobby-genki.com/en/final-fantasy/88094-final-fantasy-cactuar-plush-reissue-4988601325936.html and
  https://www.amazon.com/Square-Enix-Fantasy-Cactuar-Stuffed/dp/B01BHQRS1O: the official plush has a round body,
  right-angled stubby limbs and three dark points for a face.
- https://finalfantasywiki.com/wiki/Cactuar (yellow quills), https://ffcompendium.com/h/espmon/cactuar.shtml
  ("cute, bemused look").
- Chibi art: https://www.redbubble.com/i/sticker/Cactuar-Chibi-by-artmonbynaro/52180685.EJUG5,
  https://www.deviantart.com/lcibos/art/SD-Cactuar-from-FFXII-color-48636648. Cute = big, low, glossy eyes,
  blush, a round body, short limbs.

## Variants (`AutosaveCactuarSprite.Look`; all face the camera)
- **Sprint**: B555's look as first shipped, kept for comparison.
- **Button**: a ball body, big low eyes with a teal lens and two glints, blush, an "o" mouth, three yellow
  quills, short chunky 90° limbs.
- **Plush**: a pear body with a belly patch, soft pale palette and thick round limbs.
- **Haniwa**: a taller body, faint ribs and an oblong haniwa mouth.
All keep the two-pose sprint with hop and squash. Limb normals now blend across each joint (B555 had a hard seam).

## Pick: Button (`Shipped = Look.Button`)
I compared all four at real size (64×51 px, the owner's 2629×1356 screen at 85% UI) and at 4× beside Sprint.
Button reads cutest at real size: the eye glints, blush and quills survive the mips, and the round silhouette
stays clean. Plush washes out pale on sand. Haniwa is the most like the series but darker and stern. Sprint's
small, high eyes vanish at real size.

## Page
http://x-boss:10435/ffxu/cactuar-cute/index.html (compare viewer, stills, 60 fps clips per look, lockstep clip).

## Indicator rules kept
Same 10-frame 160×128 sheet, 15 anim fps, 3 mips, trilinear. It is drawn once on a worker
(`FrameWorkers.Run`), with zero per-frame work, and scales with the UI. No changes to AutosaveChocobo.cs.
Lua: stays C# (a worker-built texture, nothing to script).

## Tests
- Design harness (plain .NET): all 4 looks pass the EditMode sheet thresholds, and every joint is 90° and inked.
- `check-test-filter.py "AutosaveChocobo|Autosave|AllocationWindowsRuleTests|UiOrderTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard"`: ok.
- PENDING: `tools/unity.sh check`, `tools/unity.sh test EditMode <filter above>`, `tools/unity.sh build linux64`,
  and the live hidden clip (devsave 82 to bika02, `--look=classic`, `--mute`). This machine had 3-8 GB free from
  19:50 to 21:05 (PROMPT gate: 10 GB). They run on x-left once B556 lands (lead 21:0x).

## Notes
- Tests iterate `AutosaveCactuarSprite.Looks` (TestCaseSource), so a new look needs no new case.
- Review: the lead's (per RULES).
