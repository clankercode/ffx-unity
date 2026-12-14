land
reviewed head 0cd75192e

# B337 speaker-names-2: independent review

Reviewed implementer head `0403ea268` against `docs/lanes/briefs/B337-speaker-names-2.md`, `upstream/ffx-rust`, all 397 event scripts / 863 battle formation scripts / 8 shipped languages, and live captures of both owner reports (`mtgz02` Window 1 and the fayth's plain-text line). Fixed three real gaps in `238f73aec`, `e06fb2687`, and `0cd75192e`, each with fail-before tests.

## 1. Rule-as-a-class audit

Verified against `upstream/ffx-rust` (`TOSetMessageType` `0x008b8bb0`, `TOInitMessageCallBack` `0x008df6d0`, `TODrawMessage` `h4_d5.rs`, `TODrawMessageWaitNamesp` `h4b_h.rs`, `TODrawMovieMessageWaitNamesp` `m5b_menu.rs`, `TkMenuMessageLayout2_008de5d0` `tk.rs`, `TODrawAMES*` `tolib.rs`): `g_MsgWindows[i] + 8` (`type & 0xf`) selects Namesp (`2 | 3`) vs plain (`0 | 1`), and `g_MessageWindowMode == 1` (`0x0186_59bc`) forces `TODrawMovieMessageWaitNamesp`.

| Message class | Game flag & window | What changed & review check |
|---|---|---|
| Field dialogue (any window) | `kind 2` (`0x2002`/`0x3002`), `Style 1`, `Anchor 4`, Windows 0–2 | Native marks line 0 from `+8`; C# dropped `m.Window == 0` in `IsSpeakerEligible` and keyed `IsBorderlessLabel` on `Anchor != 4`, unlocking 417 Window 1–2 cutscene lines across 34 rooms (incl. `mtgz02`). |
| Movie subtitles | `kind 2` (`0x2002`), `Style 1`, `Anchor 4`, `g_MessageWindowMode == 1` | Native `speaker_line_for_window` previously ignored `g_MessageWindowMode == 1` (`TODrawMessage` dispatches to `TODrawMovieMessageWaitNamesp` unconditionally in mode 1). Fixed in `238f73aec`. |
| Battle dialogue (`EVJIMAKU` / `CENTERMES`) | `0x2002` / `0x6002` / `0x2402` (`kind 2`, `Style 1`, `Anchor 4`) | All 887 battle dialogue calls use `kind 2` (`Style 1`); all 271 `TODrawAMES` battle tutorial boxes use `kind 0` (`Style 0`). Battle help/status slots 16–17 remain excluded (`slot < 16`). |
| Al Bhed windows (`0x6002` / `0x7002`) | `kind 2`, `+0x10 == 0x4000` | `albhed_text` skips Al Bhed conversion on line 0 when `speaker` is true, matching `TODrawMessageWaitNamesp`. Fixed a latent bug (`238f73aec`) where a `{0a:xx}` colour code on a skipped speaker line left `known_color` stale for line 1. Plain `0x4000` (`kind 0`, e.g. `bika0200:2`) still translates line 0. |
| Multi-page messages | `shown_page` (`+0x94..+0x98`) per `{01}` page | Audited all multi-page Namesp messages: FFX repeats the speaker line (or empty `\n`) on line 0 of every page (`bsil0000`, `klyt0300`, `scene2`, `slik0000`). Because `shown_page` slices per page, each page is evaluated independently. |
| Blitzball | `bltz0201` w0 `(256,448,4)` (`0x3002`, 60 farewells), `bltz0000/0005/0006` announcer/commentator, vs `w6` encounter log / corner stat tags / menus | **Broken in `0403ea268`:** `IsSpeakerEligible` widened `!blitz` to `!(blitz && IsCornerAnchor(frame.Anchor))`, but `UsesGamePitch` still returned `true` for every 2+-line `bltz*` window (`pitched == true`), making the change dead code for every blitzball speaker subtitle. Fixed in `0cd75192e` via `IsBlitzCentredSubtitle` while keeping unmarked `Window 6` encounter logs, `Window 4` prize lists, corner tags, and menus pitched. |
| Route-map labels | `swin*`/`slik*`/`kami*` `Style 1`, `Anchor 0` (0 use `Anchor 4`), empty line 0 | Verified across all route-map scripts: every borderless route-map label has `Anchor != 4` (keeps `IsBorderlessLabel == true`) and empty line 0 (`namesp_speaker_line == false`). |
| Tutorials & `kind 0/1` boxes | `kind 0/1` (`0x0000`/`0x0001`/`0x2000`/`0x2001`), 78 calls use `Style 1` | **Broken in `0403ea268`:** when native omitted `{08:53}` on a `kind 0/1` `Style 1` bare window, `MessageView.SubtitleParts` still fell back to B250's saved party-name text lookup (`snap.Save.Members`), splitting line 0 whenever it matched a saved/renamed party or aeon name. Fixed in `e06fb2687` so live native windows follow `SPEAKER_MARK` exclusively. |
| Empty-line-0 narration | `kind 2`, `\n...` or control codes / spaces (`0x3a`/`0xfe`) only | `namesp_speaker_line` returns `false`. Checked all 4 shipped charsets (`us`, `jp`, `kr`, `ch`): `0x3a` is the space / full-width space (`U+3000`) in all four; 0 JP Namesp line 0s use `0x5c..0x5e`. Also excluded non-drawing icon packet codes `0x14/0x15/0x18` (`238f73aec`). |

Note on the implementer's `audit_scripts.py`: line 179 keyed TOML messages by `m['id']` instead of `m['index']`, leaving `script_audit.json`'s `both_kinds` empty. Re-auditing `msg_kinds.json` directly found 7 event messages (`bika0100:97`, `bika0200:68`, `bika0300:45`, `hiku1500:38`, `lchb1200:257`, `sins0700:10`, `ssbt0300:55`) and 2 battle messages tagged `[0, 2]` by the linear scanner; disassembling `lchb1200:257` and `sins0700:10` confirmed both actually open exclusively with `0x2002` (`both_kinds = 0` holds).

## 2. Findings & fixes

1. **`238f73aec` — `lane(speaker-names-2): harden TO kind read, movie mode, Al Bhed color`**
   - `msg_window_kind`: switched to `checked_add(8)` and `mem.read_overlay` checks so an unmapped `to + 8` returns `None` instead of silently `Some(0)` and a high pointer cannot overflow.
   - `speaker_line_for_window`: honours `g_MessageWindowMode` (`0x0186_59bc`) `== 1` even when `kind` is `0 | 1` (0 extra reads on normal `kind 2/3` lines via short-circuit).
   - `albhed_text`: resets `known_color = None` if `{0a:xx}` appears on a skipped speaker line so line 1 still emits `ALBHED_COLOR_UNTRANSLATED` (`{0a:a1}`).
   - `namesp_speaker_line` / `draws_after`: excluded non-drawing icon packet codes `0x14`, `0x15`, `0x18`.
   - Tests (`message_text/tests.rs`): `msg_window_kind_handles_unmapped_kind_field_and_pointer_overflow`, `movie_window_mode_uses_namesp_even_for_kind_zero`, `namesp_albhed_speaker_color_resets_before_untranslated_body`, `namesp_ignores_non_drawing_icon_packet_codes` — all 4 failed before the fix (exit 101) and pass after.
2. **`e06fb2687` — `lane(speaker-names-2): keep unmarked live windows from party fallback`**
   - `MessageView.IsSpeakerEligible`: added `marked` and `liveNative` parameters (passed `marked, liveNative: frames` from `MessageView.Render`) so live native windows never fall back to B250's party-name lookup when unmarked (`kind 0/1` or refused by native), while synthetic `--blitz-test-line` and non-native tests keep the fallback.
   - Test (`GameUiTests.cs`): `UnmarkedLiveWindowNeverSplitsEvenWhenFirstLineMatchesPartyName` — failed before (exit 2) and passes after.
3. **`0cd75192e` — `lane(speaker-names-2): skip game pitch for centred blitzball subtitles`**
   - `MessageView.IsBlitzCentredSubtitle`: exempts centred (`Anchor == 4`) bare `Style 1` choice-free `Window 0` subtitles and core-marked `Anchor == 4` commentary lines inside `bltz*` events from `UsesGamePitch`, unlocking the 60 `bltz0201` free-agent farewells and 11 `bltz0000`/`bltz0005`/`bltz0006` announcer lines without affecting unmarked `Window 6` encounter logs, `Window 4` prize lists, corner tags, or menus. Updated `docs/dev-tools.md`.
   - Test (`GameUiTests.cs`): `BlitzballCentredSubtitlesSkipGamePitchWhileEncounterLogAndMenusStayPitched` — failed before (exit 2) and passes after.

## 3. Native safety, lifecycle, ABI & cost

- **Bounds & stale/reused windows:** `window >= 8` returns `None`; `to == 0`, unmapped `to` / `to + 8`, pointer overflow, or inactive `+0 == 0` return `None`. Verified in `ffx-system/src/window.rs` & `tolib.rs` that `TOInitMessage` zeroes the 0x130-byte record before `TOSetMessageType` writes `+8` and `TOOpenMessage` sets `+0 = 1`; `TOCloseMessage` keeps `+0 = 1` while fading (state 3) and `clear_message_slot` zeroes `+0` on finish. Because `Overlay` tracks `TO_MSG_WINDOWS + window * 4`, `to + 0`, and `to + 8`, closing/reopening a window with a new kind invalidates `TextCache` immediately (verified by `changing_window_msg_kind_invalidates_text_cache`).
- **C ABI compatibility:** `ffxu_message_text` and `ffxu_message_windows` (`WINDOWS_LEN = 268`) signatures and encodings are completely unchanged (`nm -D` verified exports on the installed `libffx_unity_core.so`).
- **Per-frame cost & allocations:** Warm native hit checks 3 tracked reads (10 bytes total: pointer + `+0` + `+8`) and allocates **0 B** (replacing `MACRO_DIC` + 360 B of `SAVE_CHR_NAMES` tracked reads on plain-text speakers). On the C# side, `IsBorderlessLabel`, `IsBlitzCentredSubtitle`, `IsSpeakerEligible`, `HasSpeakerMark`, and `Window.GetSubtitleParts`'s cached steady-state path add **0 B/frame** (and skipping B250's party-name loop on unmarked live narration avoids `text.Raw` Base64 key allocations on new narration lines).

## 4. Live captures inspected (developer saves only)

Inspected cropped subtitle sheets from both the new `0cd75192e` player (`.scratch/speaker-names-2/review-pics/crops/`) and the implementer's 4-style/JP sheets (`.scratch/speaker-names-2/pics/crops/`):
- **`mtgz02` (owner report 1, Window 1 cutscene — missing from implementer's pictures; captured live via `--devsave=91 --blitz-warp=285,0 --blitz-talk=285@-181.7;-15.0;-189.3`):**
  - `review-pics/crops/mtgz02-en-sheet.png` (24 lines, both Window 1 `bare 1:...` and Window 0 `bare 0:...`) and `review-pics/crops/mtgz02-jp-sheet.png` (Window 1 `bare 1:...`): every speaker (`Rikku`, `Tidus`, JP equivalents) splits cleanly onto its own styled Tinted speaker line above the body text, scaled at 140%, pixel-identical in both **Remastered** and **Classic** (`box 666,736 268x148` in both looks).
- **Fayth plain-text speaker & `bvyt13` (owner report 2):**
  - `review-pics/crops/znkd05-en-sheet.png` (`--devsave=93 --blitz-warp=134,0 --blitz-talk=134@254.9;-12.5;24.3,165:4`): `Fayth` splits cleanly above `Welcome home.` in both **Remastered** and **Classic** (`003-bare.png` / `004-bare-classic.png`), alongside `Tidus` (`006-bare.png` / `007-bare-classic.png`).
  - `review-pics/crops/bvyt13-en-sheet.png` (`--devsave=71 --blitz-warp=227,0`): `Tidus` and `Auron` split cleanly in both **Remastered** and **Classic** inside Bevelle's Chamber of the Fayth (`bvyt13`).
  - `pics/crops/fayth-en-4styles.png`, `pics/crops/former-misses-jp-Tinted.png`, `pics/crops/znkd05-jp-Tinted-sheet.png`, `pics/crops/fayth-jp-Tinted-sheet.png`, `pics/crops/luca22-jp-Tinted-sheet.png`: `Fayth` / `祈り子` and JP stadium announcer/commentator (`アナウンサー`, `解説者`) split cleanly across all four styles (`Tinted`, `Badge`, `Gold`, inline `Legacy`).

## 5. Checks run on `0cd75192e`

- `tools/native.sh clippy`: EXIT 0 (0 warnings).
- `tools/native.sh test linux`: EXIT 0 — **754 passed, 0 failed, 4 ignored, 0 game-gated skipped** (including 50/50 `message_text::tests`).
- `tools/native.sh build linux` + `tools/native.sh install-unity linux`: EXIT 0 (installed `libffx_unity_core.so` built at `238f73aec`).
- `tools/unity.sh check`: EXIT 0 (`FFXU compile ok`).
- `tools/unity.sh test EditMode "MessageView|MessagePages|GameUi|Shadow|Subtitle|BlitzTests|MapLayers"`: EXIT 0 — **204/204 passed, 0 failed, 0 skipped** (`GameUiTests` 44/44, `BlitzTests` 26/26, `MessageViewBareTests` 24/24, `SubtitleScaleTests` 25/25, `ShadowTests` 21/21, `ShadowRuleTests` 20/20, `MapLayersTests` 13/13, `MessagePagesTests` 4/4, `MessageTextTests` 1/1, etc.).
- `tools/unity.sh build linux64`: EXIT 0 (`Succeeded (0 errors)`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/speaker-names-2-review tools/xleft.sh --host x-left sweep 7 15 27`: EXIT 0 — **3/3 PASS exact** (`7: mean=9.18, 23.8 s`; `15: mean=6.889, 26.2 s`; `27: mean=6.68, 24.2 s`; median/worst 6.889/9.180).
- Both boxes cleaned: `--host x-left clean --all` (588M removed) and `--host x-boss clean --all` (754M removed); raw full-screen captures removed, keeping only cited crops and logs under `.scratch/speaker-names-2/review-pics/`.

## 6. Follow-ups

None blocking. Only original shipped-game data quirks remain where original FFX itself treats line 0 as a speaker inside `0x3002` (`bika0300:45` in FR/SP/IT omits its leading `\n`; `bvmm0600:18` in JP/DE/KR is unreachable cut debug text).

## Owner check

try in build NNN: in both Remastered and Classic with Settings › Interface › Subtitle speaker set to Tinted, Badge, Gold, and Legacy, play Mt. Gagazet (`mtgz02`, Window 1 dialogue), a fayth conversation (`bvyt13` or `znkd05`), and a blitzball farewell/announcer subtitle — verify every speaker name appears on its own styled line above the dialogue (inline in Legacy) while `kind 0/1` boxes, tutorials, choices, blitzball encounter logs, and route-map labels stay unsplit.
