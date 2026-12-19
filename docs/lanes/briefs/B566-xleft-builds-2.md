# B566 xleft-builds-2: remote Unity runs on x-left, the three bugs found live

Follow-up to B556 xleft-builds (landed b5844e6be; `FFXU_UNITY_HOST=x-left tools/unity.sh check|test|build`).
Found live on 2026-12-20 while lanes B560/B563/B564 used it and release 262 waited on them.

## What is known

1. **Local slots held while waiting remotely.** A remote run takes this machine's build/Unity slots
   (`.scratch/build.lock`, 3 slots) before it waits for x-left's single editor host lock
   (`/data/shared/ffxu-runs/.unity-host.lock`). Two remote runs queued behind one cold x-left shader compile held 2 of
   the 3 local slots for 25+ min and blocked release 262's build. A remote run should not hold a local slot while it
   only waits for x-left (take the host lock first, or give the local slot back while waiting).
2. **Exit status (done by the lead, 9b1beccbd).** A trailing `[[ ... ]] && cmd` at the end of the linux64/settings
   cases and in `remote_fetch_player` made a good build exit 1 under `set -e`. Check the rest of `tools/unity.sh` and
   `tools/release.sh` for the same pattern (fix the class: any `[[ ]] && cmd` that can be a function's or branch's
   last command), and add a shell test that a successful remote build exits 0.
3. **Remote EditMode crashes with no display.** The x-left ssh session has DISPLAY and WAYLAND_DISPLAY unset
   (XDG_SESSION_TYPE=tty). Any EditMode test that builds `Ui` (PauseView → OptionsPanel ctor, `OptionsPanel.cs:140`,
   `Screen.GetDisplayLayout`) SIGSEGVs the editor (address 0xe8); the result XML comes back as 0 bytes. Seen in B560
   (SettingsChoiceGroupsTests), B564 (`ModdingTests.Api40TheModsPageCardShowsByOnlyWithAnAuthor`) and
   flora-target-outline. Log: `/data/projects/ffx-unity-wt/autorun-item-stop/.scratch/autorun-item-stop/xleft-test.log`
   (read only; copy what you need into your own `.scratch/`).
   Fix both sides: give the remote editor a display (a private Xvfb started and stopped by the run, on a free display
   number, only our own process; check it is installed on x-left first), and make `OptionsPanel` (and any other
   `Screen.*` display query at construction) safe when there is no display. Also make `tools/unity.sh` report an
   editor crash / 0-byte or missing result XML as a clear FAIL, naming the crash line from the editor log.
4. **No time limit on a hung remote editor.** Add one (generous; a cold x-left compile takes ~20 min), and on expiry
   kill only that run's editor by its exact PID on x-left and free the host lock.

## Do

- Tests first: shell tests in the style of `tools/test_unity_remote.sh` (fake host) for 1, 2 and 4; an EditMode test
  that builds OptionsPanel with no display (or the guard's logic in isolation) for 3.
- Then one live proof on x-left: `FFXU_UNITY_HOST=x-left tools/unity.sh test EditMode "SettingsChoiceGroups|Modding"`
  passes with a real result XML, and a remote `build linux64` exits 0.
- Docs: `docs/dev-tools.md` remote section.

## Checks

`tools/test_unity_remote.sh`, `tools/test_unity_scripts_only.sh`, `tools/test_unity_quickcheck.sh`, the new tests,
`tools/unity.sh check`, `tools/unity.sh test EditMode "<filter>"` locally, then the live x-left proof above.

## Rules for x-left

Touch only our own folders (`/data/shared/ffxu-runs/...`, the remote project copy B556 uses) and our own processes,
by exact PID. Trackmania and other users' processes run there: never kill them, never use `pkill`/`pgrep -f`/`killall`.
Leave the stray `sleep` processes there alone.

## Not this lane

The menu-open bug-report gate flake (B567).
