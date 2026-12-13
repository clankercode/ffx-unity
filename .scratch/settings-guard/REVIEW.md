land with follow-ups
reviewed head 77b26a294 (fixes on top: dcc18c402)

# B286 settings-guard review (Opus, medium)

## Findings

1. **The guard still catches a test: confirmed.** I planted a test that wrote `settings.json` into a fake data folder
   and sent it through `EvaluateChange` with the real `/proc` probe. The owner's player was live on the real folder
   the whole time (PID 378962, `./linux64/FFXUnity.x86_64 --language=en`, no `--data-dir`, no `FFXU_DATA_DIR`). The
   result was a hard **Failed**: "a test changed the machine's real settings files / Live player: none seen /
   settings.json (was <missing>; now 2 B, mtime ..., sha256:...)". So a player on another folder doesn't mask a
   test's write. I did not plant a write to the real folder itself, because the rules forbid touching
   `~/.config/unity3d/`. `SavingTheRealSettingsIsRefused` still covers the save guard. Plant removed (never committed).
2. **Live-player rule: sound, with two holes, both fixed in dcc18c402.**
   - `comm` is checked first, then `status` Uid, and only then `cmdline` and `environ`. Other users' FFXUnity
     processes are skipped before their `cmdline` or `environ` is read. `/proc/<pid>/stat` is read only for matches.
   - **Hole (fixed):** if our own UID couldn't be read (`myUid` null), the UID check was skipped entirely, and every
     FFXUnity process's `cmdline` and `environ` was read. The scan now returns nothing when it has no UID.
   - **Hole (fixed):** the per-process catch covered only IO, UnauthorizedAccess and Argument exceptions. Any other
     exception (for example `NotSupportedException` from `GetFullPath` on an odd `--data-dir`, or a decode error)
     would escape into `AfterTest` and fail an innocent test. Both catches are now catch-all: the scan can't throw.
   - `--data-dir` (last one wins, as in `GameSettings.FindArg`), then `FFXU_DATA_DIR`, then the default. This matches
     `Paths.Data`. A relative `--data-dir` is skipped. The player resolves it against its own working directory,
     which the scan doesn't read, so skipping is the safe side.
   - A player started more than 1 s after the earliest changed file's mtime doesn't count (test case 5).
   - Non-Linux fallback: `Process.GetProcesses` by name, assuming the default folder. It is broader (no UID or
     data-dir check), but it only applies off Linux and only ever turns a fail into Inconclusive, never the reverse.
3. **The message: right.** It names the file, old and new size, mtime (ms), the first 8 characters of the SHA-256
   (a fingerprint, not contents), the live player's PID, name and start time, and the `Player.log` time. Nothing
   from the file's values appears.
4. **Size.** Cut in dcc18c402 (−68/+41):
   - dead code: `LivePlayerSince`, `Lines`, `Same`, `LivePlayerReport.LogWriteUtc`,
     `LivePlayerProcess.EffectiveDataDir`;
   - the data-folder filter that ran a second time in `CheckLivePlayer`;
   - the three copies of the headline + Inconclusive/Fail block, now `AssertUnchanged` plus four constants.
   The file is 1158 lines (+762/−65 against ffxu-dev). Most of the rest is the four new fixture tests and the fake
   `/proc` writer. I kept them because each one pins a rule.
   - `GameSetting.ini` in the per-test set: kept. It is one more stat-and-hash of a small file, and only a write
     during a test trips it. The live-player rule covers the owner's game writing it, as it does for `settings.json`.
5. **Tests.**
   - Mutation: with the UID check removed, `IsolatedOtherUserOrLaterStartedPlayerDoesNotMaskRealSettingsWrite`
     failed ("Expected: 1 But was: 2"). The lane's red phase (4/4 new tests failing on their assertions) is in
     REPORT.md.

## Checks (on dcc18c402)

- `tools/unity.sh check`: ok (editor fallback).
- `tools/unity.sh test EditMode "RealData|Isolation|UserSettings|Modding"`: 3352 total, 3315 passed, 0 failed,
  0 inconclusive, 37 skipped (`unity-EditMode.iarbYOQL.xml`). This ran with the owner's player live, and
  `TheRealDataFolderIsUnchangedByTheRun` passed.
- `python3 -I tools/check-privacy.py`: clean.
- ffxu-dev has not moved since 3ef44cfb3: no merge needed.

## Follow-ups

- The B272 trip is consistent with the owner's player (no `--data-dir`) saving `settings.json` silently. With
  this lane, that now reports Inconclusive with the PID. Suggest the owner play with `--data-dir=...` while
  EditMode runs, or accept Inconclusive results.
- The non-Linux fallback could also check the process owner. It's low value while every run is on Linux.
