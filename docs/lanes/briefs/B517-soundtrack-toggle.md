# B517 soundtrack-toggle: switch Arranged / Original music from the settings, even mid-fight

Owner idea, build 183, Remastered. Read only its text; never load or copy a report's saves.

1. `.scratch/owner-2026-12-15/reports/2026-12-15_0128_sins03/` (Sin, Garden of Pain, a battle): "idea: add a toggle in
   the settings window for which music track is playing (original or arranged) so that it's possible to change them in
   a fight."

## What is known

- The game keeps the choice in the save: `g_SaveData+0x5ec` `soundtrack_type` (0 arranged, 1 original).
  `MenuConfig_SetBgmType` (`0x008cb0b0`) writes it from the game's own config menu; native `0x0264`
  (`Native_0264_SetBgmType`) calls `0x008cc150(v)`; `iMusicRefreshBgmType` (`0x008cc170`) passes bit 0 to
  `iMuiscSetBgmType`. Sources: `upstream/ffx-rust/docs/formats/save.md` ~l.212 and `docs/formats/script.md` ~l.1777
  (read-only). Find which of these switches the music that is already playing, not only the next track.
- The FFXU Esc/PC menu settings: `Runtime/UI/OptionsPanel.cs` (the Audio page, ~l.440: Master, Music, ...). B470
  audio-volumes and B356 esc-music are the latest audio lanes (`.scratch/landed/audio-volumes/`,
  `.scratch/landed/` in the main tree).
- Game calls run on the game thread at the frame boundary, as the save editor's writes do
  (`native/ffx-unity-core/src/save_editor.rs` + `save_editor/stats.rs`: `MsSetSaveParam` is called that way). Follow
  that pattern for the call, and its refusals (no game, title screen, loading).

## Do

1. A row on the Audio page: "Soundtrack: Arranged / Original", showing the running game's current value (read from the
   save data each time the page opens, so the game's own config menu and a loaded save stay in charge of it).
2. Changing it writes the game's own value the game's way and switches the music now: in the field, in a battle, in
   the Esc menu (where music may be held, B356). The track keeps its place if the game's own switch does; if the game
   restarts the track, say so in the report and do the same.
3. Refused (row greyed, with the reason in its description) where the switch can't apply: no game, title, loading, a
   movie. The setting belongs to the save (as in the game); say so in the row's description.
4. Tests that fail first: the native write + call rule (exact byte, the call made once, refusals), the row (value read
   on open, greyed when refused), EditMode.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/native.sh build linux` + `install-unity linux` (in
  this worktree); `tools/unity.sh check`;
  `tools/unity.sh test EditMode "OptionsPanel|OptionsPanelDescriptions|PcMenu|Audio|EscMusic|NativeExports|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (use the real class names; add yours) and `python3 -I tools/check-test-filter.py` on it.
- Live, hidden on x-boss with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/soundtrack-toggle`, developer saves only: a
  self-test that switches in the field and in a battle (`--battle=`) and logs the save byte and the music bank playing
  before and after (from the native audio log). Run with `--audio` for that run only if the bank isn't logged muted;
  never play sound on this machine's speakers otherwise.

Runner: DeepSeek-Flash (trial); Opus-medium review (native call on the game thread).
