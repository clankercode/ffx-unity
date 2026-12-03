# Lane B9 `fps-hud`: FPS and a small frame-time graph, top left, toggled with `-`

Read: `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree), `Runtime/FpsOverlay.cs`,
`Runtime/Debug/FrameHistory.cs`, `Runtime/FrameStats.cs`, `Runtime/UI/BoosterView.cs`, `Editor/BuildChecks.cs`,
`tools/unity.sh`, and `docs/building.md`. Write in English.

## Why

The owner, 2026-12-03: "show FPS and a little frame time graph in the top left. Can be toggleable with a kb binding
(`-` works for me) and on by default in dev and off by default in release."

## Scope

1. **Build flavor.** Add `FFXU.Runtime.BuildFlavor` with `IsRelease` and `IsDev`.
   - `IsRelease` is true only in a player built with the `FFXU_RELEASE` define.
   - Everything else is dev: the editor, our normal player builds and the progress builds.
   - `BuildChecks.Build` adds the define through `BuildPlayerOptions.extraScriptingDefines` when the environment
     has `FFXU_RELEASE=1`, so ProjectSettings stays unchanged.
   - `tools/unity.sh build` passes the variable through.
   - Document it in `docs/building.md`.
2. **The HUD (`Runtime/Debug/FpsHud.cs`).** A compact card in the top-left corner, about 160×48 px at 1080p, that
   scales with the UI:
   - **The FPS number**, large, from the mean of the last 0.5 s. Update the text 4 times a second, with no string
     allocation: precompute the strings for 0-999 fps.
   - **A sparkline** of the last 240 frame times, drawn below the number with `generateVisualContent` or a small
     texture. Faint guides at 6.25 ms (160 fps) and 10 ms (100 fps). Colour each bar or segment green at or under
     6.25 ms, amber at or under 10 ms, red above that.
   - Keep it readable over bright scenes: a translucent dark backing.
   - Reuse `FrameHistory` and `FrameStats`; don't add another ring buffer.
3. **Toggle.**
   - `-` (`Key.Minus`) toggles it.
   - On by default when `BuildFlavor.IsDev`, off when `IsRelease`.
   - `--fps` and `--no-fps` override the default for one run.
   - Expose `public static bool FpsHud.Visible { get; set; }` so the PC menu's Interface page (lane B7) can bind a
     "Show FPS" setting to it later.
   - Don't edit `GameInput.cs`: lane B7 (under review) adds `Key.Minus` to `OwnKey`, so `-` won't reach the game.
     Read the key with `Keyboard.current.minusKey` in the HUD.
4. **Never in automated pictures.** The HUD never shows in any run with `--shot`, `--bench`, `--ux-shots`,
   `--world-frame-times`, any `--selftest*`, or `-batchmode`. The sweep and the self-tests compare screenshots
   against references. Add a test for that rule.
5. **The other overlays.**
   - When F9's detailed frame panel (`FpsOverlay`, same corner) is open, hide the mini HUD.
   - While the HUD is visible, move the booster badges (`BoosterView`, top left) down below it so nothing overlaps.
     Lane B4 has finished, so make that small change yourself and say so in the commit.
   - Make sure it doesn't cover the first-run welcome (lane B8, `Runtime/Setup/`). Hide the HUD until the game has
     started, or check after B8 lands.
6. **Cost.** 0 B of managed allocation per frame, measured with `GC.GetAllocatedBytesForCurrentThread()` deltas over
   300 frames with the HUD visible. Under 0.05 ms of main-thread time.

## Checks

- EditMode tests:
  - the flavor default;
  - the automated-run rule;
  - the fps text cache;
  - the colour thresholds.
- `FFXU_UNITY_SOURCE=head tools/unity.sh check`, `test`, and the Linux and Windows builds.
- A player check: a screenshot of the HUD over Besaid (`--devsave=7`) in a private Xvfb run.
  - The HUD is forced on by a test-only switch, since self-tests hide it.
  - Toggle it with `-`, then take a second screenshot, now hidden.
  - Put the screenshots in `.scratch/b9/`, never committed.
- The allocation and time numbers on the real GPU through the isolation skill (the Agent desktop).
- Privacy clean.

Commit in your worktree, `lane(fps-hud): ...`. When it's green, ask the lead to land it. Report at most 300 words.
