ready f4c977c32

**Cause.** In `FFX.exe` (`graphicFieldMapLoad`, `0x00640260`; `upstream/ffx-rust` `h3_glue15.rs:428`), `LEVEL_ANALYSIS_NAME` sets `World.Level` to `/map/hiku/hiku21/`, then `TOGetFFXLang()` replaces `"hiku21"` in place (`0→hiku21`, `1→hiku22`, `2→hiku24`, `3→hiku26`, `4→hiku23`, `5→hiku25`, `9→hiku29`, `10→hiku28`, `11→hiku30`, `18→hiku27`). FFXU loaded `map`/`map2d` from `World.Level` directly, drawing Japanese `hiku21` in both Remastered and Classic while the game ran `hiku22` (`World.Language=1` under "the game's default"). The bottom bar's stylized glyphs (layer `0_8_128_18_*`) are identical decorative Spira emblems across `hiku21`/`hiku22`, not garbled text.

**Fix.** Added `Runtime/LocalizedAssets.cs` mapping `World.Language` (which already resolves "the game's default") for rooms, `menu*`, `help*`, and Chinese magic textures. Wired `StateView3D.cs` and `MapPrefetch.cs` to resolve asset paths via `LocalizedAssets.MapLevel` (`_mapAssetLevel`) while keeping logical `MapLevel`; switched `UI/ItemIcons.cs` from hardcoded `menu_us` to `MenuFolderForLanguage`; unified `UI/Arena/HelpDiagramCache.cs` (+ lang `11→help_ch`); updated `SlotsLogic`/`SlotsAtlas`/`SlotsView` to use `tex_cn/` for Chinese `magic_0697`/`0698`. Added `AirshipLanguageSelfTest.cs` and `LocalizedAssetsTests.cs`. Stayed in C# because map/texture loading runs in `StateView3D`/`ClassicLibrary`. No native changes needed (`ffx-import` already imports `hiku21..hiku30`).

**Census (71,979 VBF files, 300 map dirs, 142 2D maps):**
- `map/hiku/hiku21..hiku30` (10 variants): broken → **fixed**.
- `map/titl/titl00` (map 23) & `titl02` (348): game toggles language layers via `MapPart_LangOverride` → **ok** (verified live).
- Other 289 3D / 130 2D / 60 battle maps: no localized folder variants.
- `event/<lang>/obj/*/tex/` (10 events) & `magic/magic_*/tex_*/` (19 magics) via `FXDR`: **ok**, except `SlotsAtlas` hardcoded `/tex/` for `magic_0697`/`0698` (misses `tex_cn/`) → **fixed**.
- `menu*/d3d11/icon.dds.phyre` (8 distinct sheets): `ItemIcons` hardcoded `menu_us` → **fixed**.
- `help*/helpgra/d3d11/` (8 folders): localized; unified (+ lang 11) → **ok**.
- `flash/saveload_{jp,kr,ch}.swf` & `menu/abmap/.../aio_{es,fr,it}`: **ok** (superset / unused).

**Pictures** (`.scratch/airship-list-language/pics/`, `x-left`, `--devsave=108` Save Sphere → Board airship → Cid → Confirm List):
- English default (`lang=1`, `hiku22`): `en-remastered-{main,list}.png`, `en-classic-{main,list}.png` (`List/Input/Search`, English rows).
- Other languages: `jp-remastered-{main,list}.png` (`hiku21`), `fr-remastered-{main,list}.png` (`hiku24`: `Liste/Code/Recherche`).
- Second census room: `en-remastered-title.png` (`titl00` map 23, English logo/menu).

**Tests & sweep.** `tools/unity.sh check` ok; EditMode (`LocalizedAssets|MapLayers|ClassicLayer|Language|Texture|RoomGraph|Overdrive|HelpDiagram|Arena|ItemIcons|SelfTestRetapGuard`) 193/193 passed; 5/5 live `x-left` runs PASS (0 errors); `sweep 7 15 27` 3/3 exact (median/worst RGB diff 6.893/9.221). Cleaned `x-left` and `x-boss` (`clean --all`).

**Left in `.scratch/`.** Cited evidence only: `.scratch/airship-list-language/` (`pics/`, `STATE.md`, `PROMPT.md`, `REPORT.md`), `.scratch/xleft/` (5 logs), `.scratch/sweep/`, `unity-CompileAll.log.Bp987vAU`, `unity-EditMode.kLP6t5ps.xml`.

**Follow-ups.** None.

**Owner check.** Try in build NNN: talk to Cid on the airship bridge in Remastered and Classic with Text language on "the game's default" (English); the NavMap buttons (`List`/`Input`/`Search`) and destination list rows should appear in English (and match Japanese/French when switched).
