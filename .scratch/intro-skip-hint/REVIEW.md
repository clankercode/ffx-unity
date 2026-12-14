land
reviewed head 48790d47c

# B323 intro-skip-hint: review

Originating submission: `ready f24c5648b` (report commit `d1a0720f0`, branch `lane/intro-skip-hint`).
Review merge of `ffxu-dev`: `597f6cdae` (`ffxu-dev` `56d15756c`, bringing in B318 `speed-16x` + B325/B326 briefs; rebuilt and installed `libffx_unity_core.so` from `597f6cdae`).
Two review fix commits landed on-branch before final verification: `fbb9ae3f9` and `48790d47c`.

## Verdict

Ready to land. The intro/FMV skip hint is clean, readable, zero-allocation in steady state, matches FFXU's visual
design in both Remastered and Classic looks across 16:9 and 4:3 up to 162% Interface scale, sits clear of subtitles
and the bottom-left `Skip FMV` button, and withholds non-skip input safely without leaking into the Title menu or
blocking real skips or system hotkeys. Five review findings were fixed in two commits with unit and live self-test
coverage, and all EditMode, live `x-left`, `SkipFmvSelfTest`, and `sweep 7 15 27` checks pass on `48790d47c`.

## Findings and fixes

1. **Boot-curtain z-order `BringToFront` ping-pong during `StartupNotice`** (fixed in `fbb9ae3f9`).
   - *Finding:* While `OpeningView._curtain` (`"opening"`) was visible (`!PictureUp`), `OpeningView.Tick` called
     `UiOrder.Forward(_curtain)` every frame and `IntroSkipHintView.TickVisual` called `UiOrder.Forward(_layer)` two
     lines later. Each moved its sibling to `childCount - 1`, ping-ponging two `BringToFront()` render-data rebuilds
     every frame during the start-up autosave notice (and letting `intro-skip-hint-safe` jump over `pc-report-layer`).
   - *Fix:* Added `UiOrder.ForwardUnder(VisualElement, string aboveName)` (used by `OpeningView.Tick` for
     `IntroSkipHintView.LayerName`), switched `IntroSkipHintView.TickVisual` to `UiOrder.PlaceAfter(_layer, bootCurtain)`,
     and ordered `"opening"` before `"intro-skip-hint-safe"` in `UiOrder.FrontNames`. Added
     `IntroSkipHintTests.CurtainAndSkipHintDoNotPingPongAndStayBelowBugReports`.

2. **1-frame `AutoSkippingLogo` race on `SkipIntro = ON` cold boot, missing `StartupPackPending` block, and missing pad-block / retap guards** (fixed in `fbb9ae3f9`).
   - *Finding:*
     - `OpeningView.AutoSkippingLogo` read `_onProjectLogo && _autoSkipLogo`, which were only updated in
       `OpeningView.Tick` (`Ui.LateUpdate`), *after* `GameHost.Update` (`IntroSkipHint.ReadInput`). On the first frame
       `0x15c` arrived with `SkipIntro = ON`, `AutoSkippingLogo` was still `false`.
     - `Ui.ReadIntroSkipInput` did not include `host.StartupPackPending` in `blocked` even though `GameHost.Update`
       falls through `TickStartupPack` while waiting to load `--loadpack`, and `OpeningView.ShouldAutoSkipLogo` returns
       `false` during `--loadpack`.
     - `IntroSkipHintView.ReadInput` and `IntroSkipRules.PadMovieSkipPressed` did not check `FfxuKeys.IsPadBlocked`
       (unlike keyboard's `IsKeyBlocked`), and `IntroSkipHintView.ReadInput` called raw `host.TapUpdates` instead of
       `host.TapUpdatesIfIdle`, allowing rapid Start presses on `IntroMap` to stack multiple Start taps.
     - Pitfalls (a) and (f) (dropping a queued Start tap immediately on phase exit so it never late-skips or leaks
       into Title) were not directly pinned against `GameInput.TapUpdatesIfIdle` / `StepPacedTap` / `ClearTap`.
   - *Fix:* Replaced `AutoSkippingLogo` with `OpeningView.WillAutoSkipLogo(GameHost)` computed directly from
     `!_revealed && ShouldAutoSkipLogo(...)`; added `host.StartupPackPending` to `Ui.ReadIntroSkipInput`'s `blocked`;
     checked `FfxuKeys.IsPadBlocked` in both `ReadInput` and `PadMovieSkipPressed`; switched to
     `host.TapUpdatesIfIdle(IntroSkipRules.StartScan, 3)`; added
     `IntroSkipHintTests.QueuedStartTapIsClearedImmediatelyOnPhaseExitAndNeverLeaksToTitle`.

3. **Timing, dead `0x15c -> 0x15d` branch in `SyncPhase`, defensive USS overflow, and broken `docs/dev-tools.md` sentence** (fixed in `48790d47c`).
   - *Finding:*
     - Timing was `0.20 s / 4.0 s / 0.45 s`, and `IntroSkipHintController.SyncPhase` checked
       `(phase == IntroSkipPhase.IntroMap && _phaseMap >= 0 && map != _phaseMap)` only to execute neither inner branch
       (dead code on `0x15c -> 0x15d`).
     - `.intro-skip-text` lacked `overflow: hidden; text-overflow: ellipsis;` (unlike `.look-toast-text`).
     - In `docs/dev-tools.md`, the `--selftest-intro-skip-hint` bullet was inserted in the middle of a sentence inside
       `--selftest-intro-fire`'s paragraph.
     - `IntroSkipHintSelfTest` lacked `--intro-hint-ui-scale=` and `--intro-hint-fmv` modes to verify large Interface
       scale and FMV (`Skip FMV` + mouse hint + pad Start skip) live on `x-left`.
   - *Fix:* Tuned press-triggered timing to `0.25 s` fade-in (snappy on press), `5.0 s` hold (matching the other port's
     5 s press hold), and `0.50 s` fade-out; wired `SyncPhase`'s `0x15c -> 0x15d` transition to refresh an active hint's
     hold (tested in `ControllerFadesInHoldsFadesOutRefreshesAndHidesOnPhaseExit`); added `overflow: hidden;
     text-overflow: ellipsis;` to `.intro-skip-text`; moved `--selftest-intro-skip-hint` to its own clean paragraph in
     `docs/dev-tools.md`; added `--intro-hint-ui-scale=` and `--intro-hint-fmv` to `IntroSkipHintSelfTest`.

## Input safety, pitfalls, and soft-reset audit

- **Withholding & no stuck keys:** `GameInput.WithholdUntilReleased` (`_blockedKeys[s] &= key.isPressed` every `Poll`),
  `WithholdPadButtonUntilReleased` (`barrier.Buttons &= state.Buttons`), `WithholdMouseButton`
  (`_blockedMouse[i] &= pressed`), and `BlockHeldInput` (clears on release of each held control) cannot leave a key,
  pad button, trigger, or mouse button stuck held. Non-skip presses only withhold that control, never blocking real
  skip, Title menu, Name entry, or first field control.
- **System hotkeys:** `Esc`, `F7`–`F12`, `Insert`, `~`, `-`, `[`, `]`, modifiers, `Ctrl+Shift+Arrows`, and pad
  `Select`/`View` (when opening the PC menu) are all classified `Ignore` and continue to work normally.
- **Early notice skip (`OpeningView.SkipNotice`):** Runs the exact same three statements as the 2.0 s timer finish
  (`game.OpeningFinish()`, `_finished = true`, `Ui.Show(_notice, false)`), gated on `NoticeShowing`
  (`!_revealed && !_finished && _noticeSince >= 0`, only true after `state.Waiting` was observed).
- **Cold-boot `SkipIntro` gate:** Saved `SkipIntro = ON`, `--skip-intro=on`, `--skip-opening`, and self-ending/devsave
  automation (`UserSettings.Automated`) all keep `_skipIntro == true` (`ShouldAutoSkipLogo == true`,
  `hideLogoMap == true`), preserving existing auto-skip behavior identically.
- **Other port's pitfalls:**
  - *(a) Late skip dropped:* Start is only queued when `phase == IntroSkipPhase.IntroMap && !mapChange`, via
    `TapUpdatesIfIdle`, and cleared immediately by `ClearTap(0x30)` on leaving `IntroMap`.
  - *(e) FMV owns its own skip:* `MovieView.Skip()` remains the sole FMV skip path; `SkipFmvButton` clicks pass
    through untouched (`ClassifyMouseClick` returns `Ignore` over `SkipFmvButton`), and pad `Start` invokes
    `MovieView.Skip()` cleanly.
  - *(f) No Title leak:* Pinned by `QueuedStartTapIsClearedImmediatelyOnPhaseExitAndNeverLeaksToTitle` (EditMode) and
    verified live in `IntroSkipHintSelfTest` (0.8 s dwell on idle Title with `TitleChoices.Cursor >= 0` and
    `OwnedSaveKind == 0`).
- **Soft reset:** Audited `upstream/ffx-rust` (`ffx-menu/src/m5m_d.rs:141` `TkSoftWareReset` → `PostReset(1)` →
  `ffx-sg/src/m5main_init.rs:454` `SendMessageW(g_hWnd, WM_CLOSE, 0, 0)` → `ffx-host/src/window.rs:96`
  `Stop::Milestone("the window was closed (WM_CLOSE)")`). On PC `FFX.exe` / `ffx-rust`, soft reset closes the native
  game session (bringing up `GameStoppedView`, whose "Return to title" relaunches with `--skip-opening`) rather than
  re-entering `0x17 -> 0x15c -> 0x15d` in-process (note `.scratch/intro-skip-hint/PHASES.md` inaccurately claimed
  `TkSoftWareReset` re-enters `0x17 -> 0x15c -> 0x15d`). In-process re-entry into `0x15c`/`0x15d` is reached via Game
  Over (`AtelJumpGameOver`, verified live via `SavesTestHook(1)`) and Title idle (`loopdemo`).

## What the pictures show

Inspected the implementer's 4 stills (`.scratch/intro-skip-hint/intro-skip-hint-{kb,pad}-{remastered,classic}.png`)
and captured 11 new stills on `x-left` (saved untracked under `.scratch/intro-skip-hint/review-shots/`):

- **16:9 (1280×720) at 100% scale** (`16x9-100-{kb,pad}-{remastered,classic}.png`, reviewed head `54354c29b`):
  `Press [B] to skip` and `Press [Menu] to skip` sit crisply in the bottom-right (`bounds=(1405,829,168x44)` in
  1600×900 panel units), matching FFXU's dark teal + `#84c8ba` left-accent + amber `#ffe1aa` badge in Remastered and
  crisp square dark slate + `#d6e2f5` border + white text/badge in Classic.
- **4:3 (1024×768) at 100% scale** (`4x3-100-{kb,pad}-remastered.png`, reviewed head `54354c29b`): anchored cleanly in
  the bottom-right safe area (`bounds=(1405,1130,167x42)`), crisp and unclipped.
- **16:9 (1280×720) and 4:3 (1024×768) at 162% max Interface scale** (`16x9-162-{kb,pad}-remastered.png`,
  `4x3-162-{kb,pad}-classic.png`, final head `48790d47c`): scales cleanly with sharp SDF typography and generous
  safe-area margin (`bounds=(797,488,163x39)` at 16:9 162%; `bounds=(795,672,165x41)` at 4:3 162%), zero clipping.
- **FMV (`LCI_us`, `--devsave=22`) at 4:3 (1024×768) and 162% max Interface scale**
  (`fmv-4x3-162-mouse-remastered.png`, final head `48790d47c`): `Skip FMV` (`24,675,126×41`) sits bottom-left and
  `Press [End] to skip  ·  or click Skip FMV` (`620,672,340×41`) sits bottom-right on the same baseline with 470 panel
  units of open space between them, below the 16:9 letterbox frame and clear of subtitles, matching `Skip FMV`'s
  palette.

## Checks

- **Compile:** `tools/unity.sh check` on `48790d47c` → `FFXU compile ok` (0 errors).
- **EditMode:** `tools/unity.sh test EditMode "Opening|Movie|SkipFmv|CutsceneSkip|IntroSkip|Controls|Pause|UiOrder|SelfTestRetapGuard"` on `48790d47c` → **342/342 passed, 0 failed** (including `IntroSkipHintTests` 0 B/frame steady-state `AllocCounter`, curtain ping-pong guard, Start-tap leak clearance, and `SelfTestRetapGuard`).
- **Live on `x-left` (`48790d47c`, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/intro-skip-hint-review`):**
  - Cold start Remastered (16:9, 162% scale, campfire `0x15d`): **PASS** (`titleCursor=1`, 0 errors).
  - Cold start Classic (4:3, 162% scale, campfire `0x15d`): **PASS** (`titleCursor=1`, 0 errors).
  - FMV mode (`--intro-hint-fmv --devsave=22`, 4:3, 162% scale, `LCI_us`): **PASS** (keyboard `End`, mouse `End` + `Skip FMV` clear of `SkipFmvButton`, pad `Start` skips FMV, 0 errors).
  - Game Over Remastered (`--devsave=7`): **PASS** (`introMap=15c kb='B' pad='Menu' titleCursor=1`, 0 errors).
  - Game Over Classic (`--devsave=7 --look=classic`): **PASS** (`introMap=15c kb='B' pad='Menu' titleCursor=1`, 0 errors).
  - `SkipFmvSelfTest` (`--selftest-skip-fmv --devsave=22`): **PASS** (`movie=LCI_us.webm clicks=1 closed-in=0.01s`, 0 errors).
- **Sweep (`7 15 27` on `x-left`, `48790d47c`):** **3/3 PASS, 3/3 exact map/update matches**, 3/3 within 12/255 (`7: 9.224`, `15: 6.889`, `27: 6.681`).
- **Privacy:** `python3 -I tools/check-privacy.py` → `privacy: clean`.
- **Cleanup:** `x-left` and `x-boss` `clean --all` run; local `.scratch/xleft`, `.scratch/sweep`, and `.build/player` removed. Kept in `.scratch/intro-skip-hint/`: implementer's files plus untracked `review-shots/` (11 cited PNGs) and committed `REVIEW.md`.

## Follow-ups

- None blocking. If a future lane changes PC `PostReset` to jump back to `0x17 -> 0x15c -> 0x15d` in-process instead
  of sending `WM_CLOSE`, our map-based `0x15c`/`0x15d` detection will cover it automatically.

## Owner check

try in build 174: set "Skip intro" Off, relaunch (or trigger Game Over / wait idle at Title), press any non-skip key, pad button, or mouse click during the startup notice, logo, campfire intro, or an FMV (e.g. Luca arrival) in both looks and at large Interface scale to see the bottom-right skip hint clear of `Skip FMV`, then press skip (`B` / `Menu` / `End`) and confirm no input leaks into the Title menu.
