ready 399d81f6

# Lane B139 `cloister-stuck`

## Cause, gate, and recovery
- **Cause:** `BugReports.cs:741,748` built `TextField#pc-report-input` at boot and hid it off-screen via `OptionsPanel.Move(_layer, false)` (`OptionsPanel.cs:40`, `translate(-100000,0)`). Clicking the window then pressing arrows (cloister offer, sphere/choice windows) focused `pc-report-input` (`x=-99601`). Post-B135 (`92e48b2c`), `OptionsPanel`'s 8 off-screen `ScrollView`s still leaked focus to `ScrollerSlider#unity-slider` (`x=-398965`), `PcMenuAudioRow` stayed focusable, `EnemyEditorView.Close`/`SetupFlow.Hide` skipped blur, and `GameInput.BlockHeld` (`GameInput.cs:423`) left `OwnKey`s (`Escape`) in `_blockedKeys`.
- **Stuck gate & recovery:** Focused `pc-report-input` made `FfxuKeys.TextFieldFocused()` (`FfxuKeys.cs:597`) true, rejecting `Esc` (`PauseView.cs:371`) and `M` (`MapView.cs:740`), while walking and pad `Start` (`PauseView.cs:608` "Cutscene paused") still worked. Opening `~` → Room map blurred `pc-report-input`, restoring `Esc`/`M`.
- **Layout warning:** None with clean focus (`layoutWarnings=0`); `MessageView.Window.Place` (`MessageView.cs:628-631`) also guards `left`/`top` in `GeometryChangedEvent`.

## Fix and overlays
- **Zero-cost shared rule (`FfxuKeys.cs:456-609`, `BugReports.cs:406-815`):** `WatchTextFocus` registers `FocusInEvent`/`FocusEvent` (`TrickleDown`) → `ShouldRejectFocus` blurs any element failing `IsElementVisibleOnScreen` (`display:none`, `visibility:hidden`, `opacity<=0`, `translate>=10000px`, disabled), skipping `BugReports.Warming`; `TextFieldFocused()` checks `IsVisibleTextInput`; `BlurHiddenFocus()` runs 0-alloc in `TickBlocked`. Removed `BugReports.SetInputFocusable(true/false)` toggles so `_input` stays set once at build (eliminating B135's 24 ms late frame; open/close matches 084).
- Disabled hidden focusables in `OptionsPanel`, `PcMenuAudioRow`, `NameEntryView`, `AnywhereLoadView`, `AtelView`, `EnemyEditorView`, `RoomGraphView`, `StateOverlay`, `SetupFlow`, `DebugLauncher`, `TestHelper`, `OperationsMenu`; fixed `GameInput.BlockHeld` (`OwnKey` skip) and `WithholdPending` clear.
- Audited `CloisterView`, `FormationView`, `ShopView`, `AnywhereLoadView`, `SkipFmvButton`, `NameEntryView`: clean. Kept in C# (engine input/UI plumbing, not Lua).

## Checks
- `--selftest-cloister-manual` (`docs/dev-tools.md`): before (`90a01aa9`, save 95) FAIL (`pc-report-input`, `Esc/M=False`, `Start→Pause`); post-B135 (`396245e8`) leaked `ScrollerSlider` + `blocked keys 1`; after (`399d81f6`) PASS x-boss (save 95 & `--devsave=7`: Besaid save sphere, Kilika offer/sphere, `LeftArrow`/`Tab`, `Esc`/`M`/`Start`, `hiddenFocus=0`, `layoutWarnings=0`) and x-left (`--devsave=7`, `34502f42`).
- `tools/unity.sh check`: ok. EditMode filtered 66/66 (1.50 s); full (`a8a35fc6`) 1968/1968 passed, 0 failed, 8 skipped.
- Existing checks: `--selftest-debug-launcher --devsave=7 --launcher-cloisters=kilika:no-sphere` PASS (x-left); `--selftest-cloister=skip` PASS (x-left/x-boss), `manual`/`prize` PASS (x-boss) on `--devsave=58 --cloister-walk=239`; `--selftest-bug-report` PASS (x-boss, longest 7.84 ms); `sweep 7 15 27` 3/3 PASS exact (RGB 6.897/9.162).
- Cost & B135 hitch (`--selftest-pc-menu-bench --devsave=7 --language=en --assume-focus --mute --pc-menu-gate-ms=6`, x-left `--exclusive`): 3/3 PASS, 0 heavy frames (vs 085 23.2/14.1/24.1 ms, `heavy=[+54: 24]`): `longest_ms` 14.52, 14.04, 13.86 (mean 4.79–5.01, p95 9.83–12.98, p99 13.86–14.52; render 1.15–1.21/1.61–1.64/1.65–1.80; GPU 3.36–3.47/5.01–5.43/5.76–5.84; idle ui 0.028 ms, 0 B). `GPU during the run: others 0.4–0.5% avg, 0.8–0.9% max, GPU busy 47–48%, shader 800–2020 MHz, mem 500–875 MHz, box CPU 20% avg, 26–28% max` (matches idle `frame_ms_max` 13.4–14.2 ms).

## `.scratch/` leftovers
- `.scratch/cloister-stuck/`: prompt/notes + cited logs (`before-merge-90a01aa9.log`, `after-merge-before-classfix-396245e8.log`, `after-fix-save95-xboss-399d81f6.log`, `after-fix-devsave7-xboss-399d81f6.log`, `after-fix-devsave7-xleft-34502f42.log`). Owner save copies deleted; x-boss/x-left cleaned.
