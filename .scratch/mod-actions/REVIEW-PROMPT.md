# Review and fix B290 mod-actions (high effort)

You own the independent review of lane B290 `mod-actions`: the worktree `/data/projects/ffx-unity-wt/mod-actions`
(branch `lane/mod-actions`). The implementer (Opus) reported `ready 2298d7fe4` (REPORT commit 7d0e4f671); its report
is `.scratch/mod-actions/REPORT.md`; the brief is `docs/lanes/briefs/B290-mod-actions.md` (owner request: a Grant AP
debug/cheat mod reached from the Esc/F10 menu, usable with many mods). The diff, `git diff ffxu-dev...HEAD`
(36 files, +2884/-12): native `cheats.rs` + `abi/cheats.rs` + headers (a frame-boundary AP grant via the game's
`MsSaveAddAP`), Mod API 12 (`ModHost.Api12.cs`, `ffxu.menu.action/remove`, `ffxu.cheats.grant_ap`), a Mods page
(`ModActions.cs`, `ModActionsView.cs`, `PauseView.cs`, `OptionsPanel.cs`, `pc-menu.uss`), a shared focus helper in
`FfxuKeys.cs`, the setting "Allow cheat mods" (`UserSettings.cs`), the bundled `grant-ap` mod, a live self-test,
`docs/modding.md`. API 13 came from B291 (merged): check the merge kept both.

## Do

1. **The game write.** Read `cheats.rs` against how other native writes run at the frame boundary (party picker,
   room warp). Check: the AP goes through the game's own path so S.Lv rises exactly as from battle (overflow, the
   99 S.Lv / AP caps, a member not yet in the party, Aeons, a KO'd member); refusals in battle, menus, sphere grid,
   room changes, saving/loading, cutscenes and the name entry are real (read from game state, not a guess); a job
   queued as the state changes can't run in the wrong state; nothing writes off the game thread.
2. **The gate.** A mod without `cheats = true`, or with the setting off, can never reach the write (also through
   API 11/13 paths, reload, a mod that registers before the setting changes, a crafted manifest). The log line and
   toast are written once per use. Lua can't pass a raw address or an unbounded amount.
3. **The Mods page at scale.** 30 mods × 10 actions: scroll, filter, keys/mouse/pad, Back/Esc order, mods with no
   actions hidden, an action removed while shown, a mod's handler that errors or runs long (budget). The shared
   `FfxuKeys.FocusOnDemand` helper: check every caller of the old focus code still behaves (Tab, text fields on
   other pages, B135's bug-report field).
4. **Docs and API version.** API 12/13 numbering, FirstApi gates, `docs/modding.md` example runs as written.
5. **Tests.** Each new test fails without its change: run one mutation yourself. Rerun the gates yourself.
6. Fix what you find, each as its own commit with a test.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test`; `tools/native.sh install-unity`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Modding|ModWindowFrame|NativeExports|PauseMenu|ModActions|Pause|OptionsPanel"`.
- Live from the head you review (`xleft.sh sync`): the self-test (see the REPORT / `docs/dev-tools.md`) on a
  developer save, one grant and one refusal, pictures you look at yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mod-actions-review tools/xleft.sh sweep 7 15 27` stays exact.

## Finish

Write `.scratch/mod-actions/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks, follow-ups, and an owner-check text.

Commit it last (`git add -f`, `.scratch/` is ignored) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mod-actions-review`.
  Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`. `--exclusive` at most 300 s,
  windowed. Never touch windows on this machine's desktop. Clean both boxes after (`--host x-left clean --all`, then
  `--host x-boss`).
- Nothing derived from the game goes into git (no game art or text). `upstream/`, ffx-rust and the game folder are
  read-only. No GPL/LGPL.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it (keep both sides).
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait.
