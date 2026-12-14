ready da3c97c32

## Cause
Anima (`s007`) carries two meshes: her body (`MeshNode0Shape`, 76.7% of vertices, within `2.05x` median radius) and four long chains (`MeshNode1Shape`, 23.3% of vertices at `3.5-7.1x` median radius, posed `290x39x259`). Because chains exceed B37's percentile trims, raw extents misclassified her as `midpoint` (`radius 169.2`, 22% disc fill) instead of `humanoid`.

## Rule
Added zero-allocation `PortraitFraming.Core` and `CoreCentre` in C# (kept in C# because it runs per-frame inside `BattlePortraits`'s CommandBuffer over posed vertices). Points within `2.2x` median radial distance from the coordinate-wise median take an O(n) fast path untouched (preserving compact models and floating-orb fiends like Gold Element `<= 2.07x`). Points beyond `2.2x` stay only if their local neighbour count within `1.4x` median radius is `>= 25%` of the body's 85th-percentile density—keeping connected limbs while dropping thin chains, whips, tails and attached props. Wired into `Measure`, `Fit`, and `BattlePortraits` quadruped yaw; `PortraitSelfTest.AeonSettled` now waits for the summoned aeon's command window + 1.2s settle.

## Census & Pictures
Live census across all 10 aeons + 17 fiend cases (`.scratch/ctb-chains/census-aeons.png`, `census-fiends.png`, `anima-sins02-before.png`, `anima-sins02-after.png`, `anima-classic-after.png`, `b37-34-0-0-after.png`), visually inspected:
- **Mode changes (2):** Anima `midpoint -> humanoid` (`22% -> 83%` Remastered/Classic, `22% -> 82%` in `sins02_02`, radius `169.2 -> 22.5`); Mindy `midpoint -> humanoid` (`43% -> 74%`).
- **Other aeons (mode unchanged):** Valefor `57%->88%`, Ifrit `57%->75%`, Bahamut `61%->84%`, Ixion `87%->80%`, Shiva `47%->45%`, Yojimbo `68%->49%` (192/192 pts fast path; delta is summon-settle angle), Cindy `47%->47%`, Sandy `53%->54%`.
- **Fiends (0 mode changes):** B37 `34,0,0` Larva `44%->44%` (both looks), Gold Element `25%->25%` Rem / `24%->24%` Classic; Dingo `63%->63%`, Water Flan `72%->73%`, Geneaux `79%->79%`, Tentacle A `44%->44%`, Qactuar `51%->52%`, Aerouge `79%->81%`, Piranha B `31%->25%` (192/192 pts, swim phase); trimmed tails/wings improved Condor `52%->59%`, Melusine `50%->62%`, Kusariqqu `45%->51%`, Buer `57%->69%`, Piranha A `76%->85%`, Adamantoise `50%->60%`.

## Checks & Review
- Fail-first EditMode tests (`PortraitFramingTests`): 4 new outlier tests failed before fix (`23/27`), passed after.
- Independent review caught `WeaponGroupTests` old lance-bloat assertion, `AeonSettled` timer reuse, in-place aliasing (`kept < 8`), and non-finite point safety—all fixed and covered.
- `tools/unity.sh test EditMode "Portrait|BattleHud|Ctb|WeaponGroupTests"`: **78/78 passed**; `tools/unity.sh check`: ok.
- `sweep 7 15 27` on `x-left`: **3/3 PASS**, 3 exact matches (median/worst RGB `6.891 / 9.259`); `x-left clean --all` run.
- Left in `.scratch/ctb-chains/`: `PROMPT.md`, `REPORT.md`, and the 6 cited PNGs.

## Owner check
Summon Anima in battle (e.g. `sins02_02`, Remastered or Classic) and confirm her CTB avatar is a tight head-and-shoulders close-up unaffected by her chains, while Larva and Gold Element (`34,0,0`) remain unchanged.
