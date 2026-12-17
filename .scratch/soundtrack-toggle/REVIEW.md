land with follow-ups

# B517 soundtrack-toggle — lead review (Opus hold until 22:00; glm paused on-peak)

Reviewed `ffxu-dev...037a8ecc6` (19 files, +1256/-7), then the fix commits 3a315ca3d (red test) and 817e973c4.

## Findings

- **Native** (`native/ffx-unity-core/src/soundtrack.rs`, `abi/soundtrack.rs`): correct. The gate refuses only no game,
  title, opening/attract, loading screen and movie; battle, menus and pause allow the switch, as the game's own config
  menu does. `apply` writes the exact byte at `g_SaveData+0x5ec` and then calls `iMusicRefreshBgmType` once; tests prove
  the order (the refresh sees the new byte) and that a refused switch writes and calls nothing. The job runs at the
  frame boundary through the save editor's ticket queue and re-checks the gate there.
- **Fixed (bug)** `OptionsPanel.ChangeSoundtrack`: a third step while a switch was running hit
  `if (_soundtrackPending) return;` and was dropped, so Arranged→Original→Arranged→Original settled on Arranged.
  The lane added a held-ticket seam and a failing test (3a315ca3d: "Expected 1 was 2 applies"), then made each step
  overwrite the queued choice (817e973c4). `TickSoundtrack` skips the queued apply when it equals the answer.
- **Fixed (nit)** `media.rs`: duplicated doc line above `MUSIC_BANK` removed (817e973c4).
- The `(_run ?? Run())` change on the Music/Ambience speed rows only reuses the effective settings cached on open;
  `Run()` still refreshes `_run`, and the Esc-music write keeps `_run` in step. No change in meaning.

## Checks

- Native clippy exit 0, native suite 1063/0/4 (lane), EditMode `SoundtrackToggle|OptionsPanel|Audio|EscMusic`
  72/72 after the fix (lane; log `review-green.log` exit 0); earlier full brief filter 161/161.
- Live x-boss (devsave 7, `--audio-log`): field and Garuda battle switch both ways, Esc row settles back; native bank
  log lines both directions. The fix is UI-only; no live rerun needed.

## Follow-ups

- Owner check: switch Arranged/Original mid-battle from Settings › Audio; the track restarts on the other bank, as in
  the game's own config menu.
- No Lua API for the soundtrack (the setting belongs to the save); add later only if a mod needs it.

## Implementer quality

DeepSeek-Flash, finished by muse-ember-1.1 (xhigh). Right: exact native rule with tests written first; honest report
of a live FAIL (Esc restore dropped while the first switch ran) and a fix for it; both-direction live proof in field
and battle with bank logs; the row description says the track restarts. Missed: the queue fix covered only a second
step, not a third (one queued step max); fixed fail-first when asked. Took no pictures (can't read images).
