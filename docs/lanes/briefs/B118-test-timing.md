# Lane B118 `test-timing`: self-tests tap keys in real time; windowed runs honour `--size`

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; "Fix the general problem" and "Test only what you touched" apply);
- the two `docs/lanes/BACKLOG.md` entries this lane closes: "Self-tests that tap keys count frames, not time" and
  "tools/xleft.sh: windowed runs ignore `--size`";
- `docs/dev-tools.md` (the self-tests and `tools/xleft.sh`), `tools/xleft.sh` itself, `tools/release.sh` (its four
  checks), and the self-tests under `unity/FFXUnity/Assets/FFXU/Runtime/` that press keys (for example
  `SelfTests/OpsCamerasQuickTest.cs` `Tap`, `SelfTests/OpsLayoutTest.cs`, `SelfTests/ControlsTest.cs`,
  `SelfTests/HotkeyCaptureTest.cs`, `Debug/Launcher/LauncherSelfTest.cs`, `Modding/ModsSelfTest.cs`; find them all
  with a grep for `Press(Key.` and frame waits).

Write in English. One commit per step (or more).

## Why (lead, 2026-12-06)

- Progress build 070's first run failed its camera check: `OpsCamerasQuickTest.Tap` holds a key 3 frames and
  releases it 2, but the operations menu's double tap is 0.35 s of real time (`DoubleTap.DefaultWindow`). x-left ran
  at about 17 fps under load, so two taps took longer than the window. The same player passed on x-boss right after.
  A release check that fails on a busy box costs a rebuild and hides real failures.
- B107's review found its "4:3 / 21:9 / 720p" pictures were all 1861×1024: windowed x-left runs never pass
  `-screen-width/-screen-height`, so `--size` does nothing there. Only the tmc (x-boss) and xvfb branches honour it.

## What to do

1. **One shared way to tap keys in self-tests**, timed in real seconds, not frames: hold and release for fixed
   short times, well inside any window the tap must hit, and, where a test needs the input to land, wait until
   the game or FFXU has seen it (the key's state, a menu opening) with a real-time timeout, instead of counting
   frames. Move every self-test that taps keys onto it; list in the REPORT each one changed and any you left (with
   why). A frame wait that only waits for a picture to settle is fine; a frame wait that stands in for time is not.
2. **A check that would catch the class**: an EditMode test of the tap helper's timing rule (taps at 15 fps and at
   300 fps both land inside a 0.35 s double-tap window), and one slow-box run: the camera check with the player
   held to about 15 fps (a frame cap flag or `--fps-cap` if one exists; add one for tests if not) passes.
3. **`tools/xleft.sh` windowed runs honour `--size`**: pass `-screen-width/-screen-height` on the windowed x-left
   branch only when `--size` is given (keep today's default size when it isn't, so cost numbers stay comparable),
   check what KWin does with a window larger than x-left's work area (say so in `--help`), and test it on a scratch
   lock and a scratch run folder (never the shared GPU lock file itself). B105 `build-speed` (Kiro) owns the build
   tools; this is a separate, small change to the run path: keep to it.
4. Update `docs/dev-tools.md` for both.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode <your filter>` (the helper's tests and the self-tests you
  touched).
- Live: the four release checks (`tools/release.sh` lists them: cameras, smoke, overdrive, walk) on x-left and on
  hidden x-boss, each passing; the camera check also at about 15 fps; two or three other self-tests you moved.
- `tools/xleft.sh run --size 1280x720` windowed on x-left gives a 1280×720 picture (`--shot`), and with no `--size`
  the size is as before.

## When done

Write `.scratch/test-timing/REPORT.md` in the worktree, first line `ready <sha>`: the helper, every self-test
changed, the slow-box result, the `--size` result, test totals. Commit it with `git add -f` as the last commit, and
stop.
