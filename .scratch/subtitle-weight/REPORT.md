ready e1e74c1a

# B200 subtitle-weight

## Cause
In the owner's 3440×1440 crop at UI 0.8, the white fill of each letter was about 1 px wide.
- B184's 2 px outline is centred on the glyph edge (UI Toolkit SDF dilates both ways), so it covered half of each Lato Semibold stem.
- The soft shadow (1px 2px 3px) then blurred the edge.
- Size was not the problem.

## Fix (Remastered bare lines only; Classic keeps B184; the "Subtitle background" band still works)
- Runtime/UI/MessageView.cs:908 `HeavyStyle(bare, classic)` is the rule.
- Window: Fill label :1386, FitFill :1391, SetBodyText :1401, SyncStyle :1412.
- Body draws only the stroke (dark glyph + 3.5 px dark outline = the glyph grown outward).
- A sibling absolute Label "Fill" draws the white Bold glyph on top, with no outline and no shadow.
- Fill is a sibling because Yoga only measures leaf Labels. It is sized from Body.layout on GeometryChanged.
- F7 restyles live (SyncBand → SyncStyle). Set sites :1158 and :1303.
- Runtime/UI/Resources/ffxu.uss:297 and :303: rules for `.message-heavy` and `.message-fill`.
- Runtime/UI/Ui.cs:61 and :352: Lato Bold (OFL, same 132055 release as Regular/Semibold) with the shared CJK fallbacks. Credit added in THIRD-PARTY-NOTICES.md.
- Runtime/SelfTests/BlitzSelfTest.cs:161: `--blitz-ui-scale=P` for pictures at the owner's UI scale. Documented in docs/dev-tools.md.
- Tests/EditMode/BlitzTests.cs:879 and :889 (two new tests).

## Pictures (.scratch/subtitle-weight/)
- compare-owner-vs-after-3440-ui80.png: owner genk13 (top) vs the lane's luca01 at 3440 UI 0.8 (bottom).
- compare-dark-3440-ui100.png, compare-luca01-3440-ui100.png: before (build 110) vs after.
- after2/crop-dark-3440-ui80.png, after2/crop-dark-1920-ui80.png. Raw shots are in before/ and after2/. after/ is stale, from a broken first run; ignore it.

## Checks
- `tools/unity.sh check`: ok.
- Player build: Succeeded.
- `unity.sh test EditMode "Message|Subtitle|Ui|Font|Blitz"`: 233/233 passed (.scratch/unity-EditMode.O2QcmVW4.xml).
- x-boss shot runs 20261210-045759-2358075, -2358076, 050333-2556175 and 050401-2569703: bare boxes found, text drawn, log-scan 0 errors.

## Cost (x-boss hidden, devsave 71 bvyt04, test line up, --blitz-cost=15, 120 s)

| | main-work mean/p95 | render mean/p95 | GPU mean/p95 (ms) |
|---|---|---|---|
| before, build 110 | 1.117 / 1.781 | 0.275 / 0.374 | 0.357 / 0.406 |
| after, lane | 1.079 / 1.687 | 0.275 / 0.370 | 0.354 / 0.423 |

- The result is flat within noise. The added Label is static text, with no per-frame work.
- GC per frame was not in this metric line. The new code allocates only when the text or the look changes (SetBodyText/SyncStyle), never per frame.
- Both cost runs exited 1 on the self-test's "no state change for 20 s" check, after the cost line was logged. That is a dark-room blitz self-test artefact, the same on before and after.

## Owner check
"In Remastered, look at a cutscene subtitle (genk13 Kimahri, luca01 Datto) at 3440×1440, UI 0.8. The letters should be bold and white, with a thin dark edge outside only and no shadow. F7 Classic keeps the old look. Subtitle background still adds the band."
