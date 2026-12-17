ready d78930a7d

Lane B526 small-ui-fixes-6 (muse-wonder-1.0, high; stills/report finished by muse-ember-1.1): four owner items from build 231, all Remastered. Code commit d78930a7d (HEAD edf2a4e41 is the handoff doc only).

## What changed

1. Lightning window/minimap (kami00): passive minimap follows `MapView.ShowsMinimap` (field+player+setting, no control needed); `ModWindows.UnderMinimap` remembers each window's last place — no top-left jump, for every `under_minimap` window.
2. Settings>Audio sliders: `WheelEvent` handlers removed from `PcMenuAudioRow`/`PcMenuScaleRow`/`PcMenuSubtitleScaleRow` (wheel scrolls page, arrows/pad still step); knob in `pc-menu.uss`: panel `#143944`, teal ring `#87cec0`, sand `#f3c787`.
3. Battle results: only non-exchange stolen+gear gets 3 columns — Gil over Items, Stolen 280px, Equipment won flex 1.4; nothing elided.
4. Desert autosave (bika*): own SDF cactuar sheet (`AutosaveCactuarSprite`, 10 frames); cactuar in bika*, chocobo elsewhere.

## Tests

Red first (`.scratch/small-ui-fixes-6/red-test.log`): compile errors CS0117/CS1061/CS0103 for new seams; PcMenu/ResultsStolen reds were runtime fails masked by those (honest note in draft). Green: `unity-EditMode.UFBu63w8.xml` 614/614; earlier green2 613/613; `check2.log` ends `FFXU compile ok`. New tests named in draft.

## Stills (checked numerically with PIL; measures in logs/measure-item*.txt)

Item1 `stills/item1-lightning/kami00-{1920x1080,2738x1338}-{classic,remastered}.png`: minimap top-right in all 4 — 1920 bounds (1678,33)-(1886,296) in expected (1623,33)-(1887,297), 2738 (2370,40)-(2696,366) in (2370,40)-(2697,367); no dark mod panel below minimap, nothing mod-coloured top-left. Bolt window absent in stills: devsave 51 counters unknown (`known=false` closes it by design) — placement is proven by EditMode tests, not live. No overlap (no bolt rect present).
Item2 `stills/item2-slider/{audio,interface}-{1920x1080,2738x1338}-{classic,remastered}.png` (8): true dims; teal/sand/panel samples present at both sizes/looks; slider self-test PASS all 4 (click-mid 50%, typed 80, Esc-cancel, arrow 85%). No pre-fix live still exists/faked — before reference is the owner screenshot in the brief.
Item3 `stills/item3-results/results-{1920x1080,2738x1338}-{classic,remastered}.png` (4): steal+flee PASS all 4 (`stolen 1, listed 1`); panel edges 312-1607 @1920 / 566-2171 @2738, bright text max x 1208/1152 @1920, 1675/1605 @2738 — inside right edge, no column past panel. Live steal+gear in one battle not captured; 3-col layout is the EditMode census.
Item4 `stills/item4-autosave/bika02-{1920x1080,2738x1338}-classic.png`, `non-desert-1920x1080-{classic,remastered}.png`: bika cactus green (56,158,71) 334px@(1839,1007)-(1864,1042) @1920, 528px@(2636,1249)-(2669,1291) @2738, pink flower present; non-desert chocobo yellow/orange, no pink. Sheets: `cactuar-sheet.png`, `chocobo-sheet.png`.

## Follow-ups / gaps

- Per-language census: long made-up names at 1600x900+2738x1338, not per-language tables.
- Item4 Remastered bika stills missing: 6 attempts fail the initial 45s field wait before warp (Classic passes identically); stamp 20261218-011035-1677817, log `logs/auto-bikarem1920-retry300.log`. Not root-caused.
- Item1 bolt window + item3 steal+gear: live capture not achieved (above); EditMode proof stands.
