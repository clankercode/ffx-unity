ready f24c5648b

Added a bottom-right intro/FMV skip hint (`IntroSkipHint.cs`, `OpeningView.cs`, `MovieView.cs`, `GameInput.cs`, `Ui.cs`, `GameHost.cs`, `ffxu.uss`) for Remastered and Classic looks, with EditMode tests and `--selftest-intro-skip-hint`. Kept in C# (not Lua) because it runs during `OpeningScreen.swf` before Lua loads, withholds inputs before `GameInput.Poll` to prevent Title-menu leaks, and reads `FfxuKeys`/`GameInput`/`MovieView` directly.

## Phase Table (details: `.scratch/intro-skip-hint/PHASES.md`)

| Phase | State Markers | Skip Input | B323 Behaviour |
|---|---|---|---|
| Start-up notice (`OpeningScreen.swf`) | `NativeOpening && NoticeShowing` (`SkipIntro` OFF) | Start (`B` / pad `Menu`/`Options`, live binding) | Added early skip (`OpeningView.SkipNotice` -> `OpeningFinish`); non-skip shows hint & withholds. |
| First `test20` init | `Map == 0x17`, `TitleChoices.Cursor < 0` | None | Not skippable; no hint. |
| Project Logo (`memochek`) | `Map == 0x15c`, `!MapChange`, `!AutoSkippingLogo` | Start (`GameButton.Start`, `0x30` / pad `0x10`) | Gated cold-boot auto-Start on `SkipIntro`; `SkipIntro` OFF plays logo & hints on non-skip. |
| Campfire / Attract (`loopdemo`) | `Map == 0x15d`, `!MapChange` (cold start, Game Over, Soft Reset, Title idle) | Start (`GameButton.Start`) | Native skip; non-skip shows/refreshes hint & withholds. |
| Title Menu (`test20`) | `Map == 0x17`, `TitleChoices.Cursor >= 0` | None | Never shows hint; `BlockHeldInput()` prevents leak. |
| Skippable FMVs (`OPN_us`, etc.) | `MovieView.IsActive`, `!Skipping`, `!skip_rejected`, `Map != 0xb8` | `FfxuAction.SkipMovie` (`End`), pad Start (wired in `MovieView.Skip`), `SkipFmvButton` | Non-skip key/pad or mouse click outside `SkipFmvButton` shows hint; hidden on `0xb8`. |

## Hint & Input Rules

- **Triggers:** Non-skip keys, pad buttons, or mouse clicks during skippable phases when no modal blocks; ignores system hotkeys (Esc, F7–F12, Insert, `~`, `-`, `[`, `]`, modifiers, `Ctrl+Shift+Arrows`, pad Select/View).
- **UI & timing:** Bottom-right inside `SafeArea` (clear of subtitles and bottom-left `SkipFmvButton`), live key or Xbox/PS pad badge, 0.20 s fade-in / 4.0 s hold / 0.45 s fade-out; re-pressing refreshes without stacking.
- **No leak:** Withheld before `GameInput.Poll`; phase exit calls `ClearTap(0x30)` and `GameInput.BlockHeldInput()`.

## Pictures (`.scratch/intro-skip-hint/`, untracked)

`intro-skip-hint-kb-remastered.png`, `intro-skip-hint-pad-remastered.png`, `intro-skip-hint-kb-classic.png`, `intro-skip-hint-pad-classic.png`.

## Cost, Tests, Sweep & Cleanup

- **Cost:** `AllocCounter` EditMode test: **0 B/frame** steady state (visible and idle).
- **Compile & EditMode:** `tools/unity.sh check` ok (0 warnings); filtered suite (`Opening|Movie|SkipFmv|CutsceneSkip|IntroSkip|Controls|Pause|UiWarmGlyphs|UiOrder|SelfTestRetapGuard`) **346/346 passed**.
- **Live on x-left (`a5ccf56d4`; `f24c5648b` merges only `B324-cid-tears.md`):** cold-start logos (`0x15c` Remastered), cold-start campfire (`0x15d` Remastered & Classic), Game Over (`--devsave=7`, Remastered & Classic) — all **5/5 PASS**, 0 errors.
- **Sweep (`7 15 27` on x-left):** **3/3 PASS, 3/3 exact** (mean RGB diff 6.681–9.258).
- **Cleanup:** `x-left` & `x-boss` `clean --all` done; `.build/player`, `.scratch/xleft`, `.scratch/sweep` deleted. Kept in `.scratch/intro-skip-hint/`: 4 cited stills, `PHASES.md`, `STATE.md`, `PROMPT.md`, `WASM-NOTES.md` (untracked), `REPORT.md`.
- **Follow-ups:** Soft Reset shares the `0x17 -> 0x15c -> 0x15d -> 0x17` path verified by Game Over; a chord-based soft-reset live test can be added if wanted.

try in build 173: set "Skip intro" Off, relaunch (or Game Over / Soft Reset), press any non-skip key/pad button/mouse click during the notice, logo, campfire intro, or opening FMV to see the live-bound hint bottom-right, then press skip to enter Title with no leaked confirm.
