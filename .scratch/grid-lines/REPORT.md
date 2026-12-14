ready 2185437d9

## Changes

1. **Readable lines.** Raised link contrast in both Remastered and Classic looks while preserving FFX's link meanings (normal cyan/blue, ruby-red lock links, active/other character colors, gold pending move). Added a single-pass dark-outlined link ribbon cell `CellEdgeLink` (`SphereGridIconAtlas.cs:29,132,508`) so unactivated and lock-blocked links read clearly over both dark shadows and bright blurred rooms with zero extra quads. Raised `EdgeLockColor` (`0.98, 0.34, 0.42, 0.96`), `EdgeClassicLockColor`, `EdgeBaseColor`, `EdgeClassicBaseColor`, widths, and other-character ribbon opacity (`SphereGridCanvas.cs:26-29,354-418`).
2. **True curves.** Replaced the 8-segment arc cap and 28–40-segment ring caps with adaptive screen-space sagitta-bounded tessellation (`ArcSegmentCount`, `BuildArcPoints`, `MaxChordErrorPx = 0.20 px`, `MaxArcSegments = 128`, `MaxRingSegments = 192` in `SphereGridCanvas.cs:20-23,323,735-792`), and applied the same rule to vanilla backdrop cluster medallions (`SphereGridVanillaBackdrop.cs:465-498`).
3. **No gaps in any stroke.** Replaced disconnected per-segment quads with a chunked indexed batcher (`_verts`/`_indices`) emitting shared-vertex mitered continuous strips (`ComputeStripMiterOffsets`, `BuildStripGeometry`, `PushPolyline` in `SphereGridCanvas.cs:799-988`) for all links, closed cluster/region rings, and interpolated miter joins on animated dashed preview routes, plus round glow join caps at active/pending travelled nodes (`SphereGridCanvas.cs:420-433`).
4. **Who unlocked a node.** Added `SphereGridBoard.UnlockedCharactersOf` (`SphereGridBoard.cs:424`) reading native `ActMask` bits, and extended the existing `_hoverBox` card (both pointer hover and keyboard/pad cursor) plus `_footerLeft` with pooled color-coded character chips (`SphereGridView.cs:524-565,1547,1771-1906`, `ffxu-sphere-grid.uss:781-852,1133-1153`).

Work stayed in C# because items 1–3 are zero-alloc UI Toolkit `MeshWriteData` generation and item 4 extends pooled `SphereGridView` elements fed directly from binary `FXSB` data.

## Pictures (x-left, devsave 109, 1861x1024 Vulkan)

All inspected visually; before in `.scratch/grid-lines/before/`, after in `.scratch/grid-lines/after/`:
- Default zoom: `01-default-remastered.png`, `06-default-classic.png` (red lock links & unactivated links now pop cleanly in both looks).
- Zoomed-in curve (300%): `02-curve-zoomin-remastered.png` (smooth arc & cluster rings, zero outer-edge notches or inner double-alpha spots).
- Zoomed out (Fit, 26%): `03-zoomout-remastered.png`, `07-zoomout-classic.png` (all links readable across full grid).
- Unlocked-by card: `04-hover-unlocked-remastered.png` (pointer hover on node #101 `Magic Defense +1` showing Tidus, Auron, Wakka, Rikku), `05-cursor-card-remastered.png` (keyboard/pad cursor on `MP +20` showing floating card + footer chips).

## Checks & Mutation

- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "SphereGrid"`: 60/60 passed, 0 failed (`editmode-final.xml`); `SphereGrid|UssStyleSheet`: 62/62 passed, 0 failed.
- New tests in `SphereGridViewTests.cs`: `ArcTessellationKeepsChordErrorUnderQuarterPixelAtAnyZoom`, `StripJoinsShareVerticesWithZeroGapAndUniformWidth`, `LinkColorsAndOutlinedAtlasCellMaintainContrastInBothLooks`, `UnlockedCharactersLookupReadsGameActMaskFromBuiltBoard`, `HoverAndCursorCardsDisplayUnlockedCharactersForActiveNode`. Each fails without its change (fixed 8-seg cap breaks chord bound; disconnected quads break join vertex continuity; old colors/atlas fail contrast bounds; empty/missing `UnlockedCharactersOf` fails lookup and chip visibility).
- Live mutation run: clamped `ArcSegmentCount` to old cap `8` -> `ArcTessellationKeepsChordErrorUnderQuarterPixelAtAnyZoom` failed (`ring sagitta at scale=0.18 worldR=40 halfW=2 segs=8: Expected <= 0.21f, But was 0.7003f`, `editmode-mutation.xml`); reverted and re-verified 60/60 green.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Cost (x-left `--exclusive`, 1861x1024 Vulkan, devsave 109)

- Before (`before-xleft.log`, `d322e0af5`): `GPU during the run: others 0.6% on average, 1.0% at most (10:07:54 gnome-shell:1.0), over 13 samples; GPU busy 26% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 27% at most`.
- After (`after-xleft.log`, `2185437d9`): `GPU during the run: others 0.6% on average, 1.2% at most (10:17:58 gnome-shell:1.2), over 12 samples; GPU busy 26% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 18% on average, 22% at most`.

| Phase | Main work mean / p95 (ms) | GPU mean / p95 (ms) | Canvas draw mean (ms) | Verts / Tris |
|---|---:|---:|---:|---:|
| `open_idle` before | 5.425 / 6.251 | 2.909 / 2.939 | 1.423 | 9,628 / 4,814 |
| `open_idle` after | 5.367 / 6.227 | 2.907 / 2.952 | 1.563 | 7,908 / 6,016 |
| `panning_default` before | 7.312 / 8.538 | 2.894 / 2.913 | 1.564 | 9,231 / 4,615 |
| `panning_default` after | 7.394 / 8.275 | 2.922 / 2.947 | 1.742 | 7,438 / 5,788 |
| `panning_zoomout` before | 10.727 / 12.325 | 3.054 / 3.067 | 4.576 | 31,195 / 15,597 |
| `panning_zoomout` after | 11.385 / 13.211 | 3.069 / 3.083 | 5.176 | 24,416 / 18,272 |

Shared-vertex strips cut vertex count by 18–22% and kept single-flush batching with ~0 ms GPU delta and <= 0.08 ms mean main-thread delta at default panning.

## Follow-ups & Cleanup

- Optional follow-up: hide the floating cursor card at full-grid fit zoom (`scale < 0.55`) since the bottom-left cursor strip already shows unlocked characters there.
- Boxes cleaned: `x-left clean --all` (removed 229M) and `x-boss clean --all`.
- Left in `.scratch/grid-lines/`: `PROMPT.md`, `STATE.md`, `REPORT.md`, `before/*.png`, `after/*.png`, `before-xleft.log`, `after-xleft.log`, `editmode-final.xml`, `editmode-mutation.xml` (cited evidence only).

## Owner check

try in build NNN: open the Sphere Grid (Remastered and Classic), verify red lock lines and unactivated links read clearly at default zoom and Fit zoom, zoom in on a glowing curved travelled path to confirm smooth arcs with no outer-edge gaps, and hover or move the cursor onto an activated node to see which characters unlocked it.
