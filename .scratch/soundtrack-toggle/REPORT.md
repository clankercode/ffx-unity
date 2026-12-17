ready 817e973c4

# B517 soundtrack-toggle — ready

## What changed

- Native (`native/ffx-unity-core/src/soundtrack.rs`, ABI `abi/soundtrack.rs`):
  the write+call rule exactly as the game does it — byte `g_SaveData+0x5ec`
  (`soundtrack_type`, 0 arranged / 1 original) then one call to
  `iMusicRefreshBgmType` (0x008cc170) on the game thread at the frame
  boundary, via the save-editor's cheat-ticket queue. Gate read from raw
  arena memory: refuses no-game, title, opening/attract maps, loading
  screen and movie; allows field, battle, menus and pause.
  `media.rs` records the bank from FMOD command 0x2e and logs
  `ffx-unity: soundtrack bank arranged|original (type N)` under
  `FFX_AUDIO_LOG=1`; `ffxu_soundtrack_bank` exposes it.
- C# interop `FfxGame.Soundtrack.cs` (state/apply/result/bank) and
  `SoundtrackToggle.cs` (state holder, descriptions, probe seam for tests).
- OptionsPanel Audio page: "Soundtrack: Arranged / Original" ChoiceRow
  after "Music in the Esc menu". Value re-read from the save every time
  the page opens and after each switch; greyed rows carry the refusal
  reason in the description label. Description states the setting
  belongs to the save, as in the game's config menu. A step made while a
  switch is still running is queued and applied when the ticket answers,
  so rapid steps settle on the last choice (found live, see below).
- `GameHost --audio-log` sets `FFX_AUDIO_LOG=1` for the run (mirrors
  `--host-cost`); self-test `--selftest-soundtrack-toggle` switches in
  the field and a battle (`--battle=F,G,N`) and in the Esc menu, logging
  save byte and bank before/after. Documented in `docs/dev-tools.md`.

## Track restart (brief point 2)

The game's own switch restarts the track: `iMusicRefreshBgmType` ->
`FmodMusic_switchBGM` stops/clears all music, switches the FMOD bank
(PS2 project vs arranged project) and re-reads/restarts loaded tracks.
Ours uses the same path, so the playing track stops and restarts from
its place on the other bank. The row description says "(the track
restarts)". Confirmed live by the native bank log lines and
`SoundtrackBank()` transitions in both directions.

## Tests (red first, honestly)

- Native red step: before the implementation, 3 soundtrack tests failed
  / 0 passed (959 filtered out). After: 5/5 ok (exact byte + call once,
  failed-refresh error, gate refusals, refusal writes nothing, state JSON).
- `tools/native.sh clippy` exit 0; `tools/native.sh test linux` exit 0,
  tally over result lines 1063 passed / 0 failed / 4 skipped.
- EditMode, filter `OptionsPanel|OptionsPanelDescriptions|PcMenu|Audio|EscMusic|NativeExports|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|SoundtrackToggle`
  (check-test-filter ok: selects all 4 new `SoundtrackToggleTests`):
  run 1 131 total / 129 passed / 2 failed (options alloc tests);
  run 2 131/130/1 (`AudioPauseTests` stale Esc-music read); run 3
  131/131; final rerun on the committed tree (filter widened by
  `SoundtrackToggle`, 161 selected) XML total=161 passed=161 failed=0,
  all 4 SoundtrackToggleTests Passed.
- `tools/unity.sh check` ok; player build `FFXU build linux64:
  Succeeded (0 errors)`.

## Live (hidden on x-boss, devsave 7, muted, --audio-log)

- Field run 1 FAIL: play phases and first Esc step correct, but the Esc
  restore step was dropped while the first switch was still running
  ("FAIL: final state value=1 (Original) ... wanted 0 (Arranged)").
  Fixed by queueing that step (4229a22d5).
- Field run 2 PASS (exit 0, log-scan ok): save byte and bank follow in
  both directions in the field and through the real Esc Audio page row
  (row text, value and bank all settle back to the start value).
- Battle run PASS (exit 0, `--battle=8,0,4` Garuda): same both-ways
  switch mid-battle; native lines `ffx soundtrack: applied
  original=true/false` and `soundtrack bank original/arranged` present.

## Lua

No new Lua API exposed. The row is a Settings-row over native save
state (the game's own config value), not a tunable own setting; mods
needing programmatic control can use the existing native exports via
the documented save-editor pattern later if the lead wants it.

## Pictures

None taken (can't read images; self-test logs are the evidence).

## Follow-ups

- Opus-medium review of the native call on the game thread (board
  assigns it) — not run by this lane.
- Owner check: switch Arranged/Original mid-battle from the Audio page
  and confirm the track restarts on the other bank as in the game.


## Lead review fixes (after first ready)

- Dropped third step while a switch runs: `ChangeSoundtrack` overwrites the queued index on every step now, so rapid steps settle on the last choice (TickSoundtrack skips when equal). Red test first (`StepsWhileASwitchRunsSettleOnTheLastChoice`, held-ticket seam; failed Expected 1 was 2 applies), then fix. EditMode `SoundtrackToggle|OptionsPanel|Audio|EscMusic`: XML total=72 passed=72 failed=0, all 5 SoundtrackToggleTests passed.
- media.rs: removed duplicated volume doc line above MUSIC_BANK; clippy clean, compile ok.
