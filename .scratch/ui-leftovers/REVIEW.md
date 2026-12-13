land with follow-ups
reviewed head 9dd89beec
fixed at e423dcdf7; ffxu-dev merged at 55cb8a351

# B263 ui-leftovers: review (Opus, medium)

## Findings

1. **Boot cost: the lane's "+0.23 ms" is too low; the real figure is ~0.7-1.0 ms.** The lane's bench ran 3
   runs per variant, not interleaved, with a 1.5 ms scatter inside each set (fr came out −1.3 ms, which is
   impossible). I wrote a temporary editor bench (21 runs per set, interleaved, a fresh Lato `FontAsset` each
   run; never committed, source in `review/ReviewGlyphBenchTests.cs.txt`, log `review/bench.log`):
   - median over the 119-glyph base (8.715 ms): it +0.67, fr +0.84, de +1.00, sp +1.00 ms;
   - the extra glyphs added alone to a font already warmed with the base set: it 0.75, de 0.94, fr 0.96,
     sp 1.09 ms (max 1.41).
   So de and sp sit at the brief's 1 ms line, in the editor. On the player the whole boot warm-up measured
   4.9 ms on x-boss (`bootWarmMs`; one call, base + de). The warm-up stays because it buys the GC drop below,
   but the brief's "under 1 ms" is met only at the edge. Follow-up (a).
2. **Runs once, active language only: confirmed.** `PauseView.WarmUp` returns once `_warmStep >= 0`, so the
   one-call batch runs on the first game frame only. `WarmLanguageGlyphs` returns early when the language is
   unchanged (`WarmedLanguage == norm`): one `TryAddCharacters` per language change, never per frame or per
   menu open. The set is `LanguageGlyphs(MessageView.LanguageCode(World.Language))`, the running language
   only; jp/kr/ch/us add nothing (EditMode test `WesternLanguageGlyphsStayNonCjkAndDoNotOverlapBaseLists`).
   **Fixed (e423dcdf7):** `Ui.cs` worked out the start language every frame until the warm-up finished
   (many frames: the picker warm-up follows), and its fallback `UserSettings.Effective()` allocates a settings
   object each time. It now picks the language once (`_warmUpStarted`).
3. **Tests fail on an unwarmed glyph: confirmed by mutation.** With `§` in a shipped Lua string
   (`lightning-dodges/main.lua:21`, title) and `¶` in a C# UI string (`CharacterRenameView.cs:70`),
   `UiWarmGlyphs` went 3/5: `EveryShippedLuaModSymbolIsWarmed` failed at `lightning-dodges/main.lua:21` and
   `EveryUiSymbolIsWarmedOrKnownMissingFromLato` at `CharacterRenameView.cs:70` (`review/mutation.xml`).
   Reverted, then 161/161.
4. **The self-tests could not fail on what they check.** **Fixed (e423dcdf7):**
   - `--selftest-glyph-warmup` passed even when a menu open grew the atlas (it only logged `chars=+N`).
     With the warm-up on it now fails (exit 1) and names the menus and glyphs; with
     `--no-warm-game-glyphs` growth is reported only.
   - `--selftest-char-rename` logged the subtitle's offset and always passed. It now fails when the
     subtitle's bottom is more than 1 px off the name's (B259's `flex-end`).
   - Both already exited 1 on a stall or missing element (`SelfTestExit.Quit(pass ? 0 : 1)`); documented in
     `docs/dev-tools.md` and `Runtime/UI/README.md`.
5. **The rename rows.** I looked at `pics/b259/char-rename-1280x720-classic.png` and both compare crops. The
   `Default: Tidus` subtitle sits on the name's baseline, the same before and after B259: dyBot 0.0 at 16:9
   and 4:3, both looks. Keeping `flex-end` is right.
6. **Timing claim: confirmed as noise; the GC drop is real** (x-boss hidden, devsave 109, `--language=de`,
   on e423dcdf7):
   - warm-up off (`--no-warm-game-glyphs`): Items worst 23.85 ms, GC 3.11 MB, `+2 Ä ö`; Abilities 22.26 ms,
     2.95 MB, `+1 ß`;
   - warm-up on: Items worst 24.15 ms, GC 0.30 MB, `+0`; Abilities 23.08 ms, 0.14 MB, `+0`.
   The worst frames are within noise (x-boss hidden runs are not frame-time evidence); the atlas growth and
   ~2.8 MB of GC per first open are gone.
7. **IL2CPP / allocation.** There's no reflection or code generation, and the self-tests' LINQ runs only in
   self-test runs. The only steady-state change was the per-frame lookup in item 2, now gone.

## Fixes

- `e423dcdf7` lane(ui-leftovers): review: self-tests fail on their subject (Ui.cs boot language picked once;
  glyph-warmup fails on atlas growth; char-rename fails on subtitle offset; docs).
- `55cb8a351` merge ffxu-dev (no conflicts; B261/B267 effects code, none of this lane's files).

## Checks (on e423dcdf7 unless noted)

- `tools/unity.sh check`: FFXU compile ok (`review/check2.log`); EditMode
  `UiWarmGlyphs|CharacterRename|UssStyleSheet|Modding|PcMenu`: 161/161 (`review/test2.xml`).
  On the merge 55cb8a351: FFXU compile ok (`review/check3.log`), the same filter 161/161 (`review/test3.xml`).
- Live, developer save 109, x-boss hidden, player built from e423dcdf7 (`xleft.sh sync` reported e423dcdf7):
  - `--selftest-char-rename --language=en`: PASS (1280x720, joined=18, all=18, align=FlexEnd, dyBot=0.0).
  - `--selftest-glyph-warmup --language=de --no-picker-3d --glyph-audit`: PASS, every open `chars=+0`,
    audit us/fr/de/it/sp unwarmed=0, bootWarmMs 4.890.
- Menu-open release check (`--selftest-pc-menu-bench --devsave=7 --language=en --pc-menu-gate-ms=6`,
  x-boss): `bench: PASS (gates)`, open_scaled menu_ms 1.635, idle_warm heap growth 0.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ui-leftovers-review tools/xleft.sh sweep 7 15 27`: 3/3 PASS,
  3 exact map/update matches, mean RGB 9.228 / 6.92 / 6.683.
- Privacy check: clean before each commit.

## Follow-ups

a. **Boot warm-up cost.** The per-language glyphs cost 0.7-1.1 ms on the editor bench (de/sp at the 1 ms
   line), and the whole boot `TryAddCharacters` is ~5 ms on the player. Option: spread the batch over the
   existing multi-frame warm-up (`_warmStep`), one slice a frame, or move the language set to the first
   frame after the picker warm-up. Not done here: the brief's limit is met at the edge, and the change
   touches the shared warm-up order.
b. The lane's REPORT cost table (+0.228 ms all-Western, fr −1.306 ms) is noise; read item 1 instead.
c. In this review I ran one `pgrep -f` lookup by mistake (no kill; the PID was then found by `ps`). Noted for
   the record.

## Left in .scratch/ui-leftovers/

`REVIEW.md`, `review/` (logs, mutation/test XML, the temporary bench source, the scripts), the lane's
`pics/`, `logs/`, `REPORT.md`, `STATE.md`. Both boxes cleaned (`clean --all`).
