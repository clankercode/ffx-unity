# A message window's text is read from the script's record, not from the line the game shows

Observed with ffx-rust's `ffx-state`, embedded in FFXU. Reproducer: the owner's save just before the Klikk fight in Baaj. Let the scene play into the fight. Rikku joins, and the game reopens message window 0 for its own line ("Gimme a break!!!").

**What `ffx-state` reads.** `read.rs::messages()` takes each window's text from the script's window record (`g_AtelMsgWindows` `0x01326d70`, `+8`). In the field, that is the line the script set (`AtelOpenChoiceWindow` and the message natives write `+8`/`+0xc`).

**What the game draws.** Text is laid out from the window's TO message record (`g_MsgWindows` `0x018676f0`, one pointer per window). Its `+0x5c` and `+0x60` (also `+0x74`/`+0x78`) hold the start of the line being shown. `+0x64`/`+0x7c` hold its end, and `+0x8c` is the typing cursor that walks it. In the field, `+0x5c` equals the script record's `+8`.

**Where they differ.** In the Klikk fight, the game puts up a battle line itself. The script record's `+8` and `+0xc` still point at the field's last line ("Just hold on. I'll get more wood!"). The TO record's `+0x5c` points at the battle line in a separate buffer. Measured on test-box:

| update | window 0 | script `+8` | TO `+0x5c` |
|---|---|---|---|
| 462 (field) | state 1 | `…598482833a777e7b…` ("Just hold on…") | same address |
| 812 (battle) | state 1 | `…598482833a777e7b…` (unchanged) | `…56787c7c743a703a71817470…` ("Gimme a break!!!") |

So any reader of `Snapshot::messages[i].text` shows a stale line whenever the game, not the script, fills a window.

**Suggested upstream fix (for the owner to choose):** in `messages()`, when the window's TO message record is in use (`u16 +0`), and its `+0x5c` is set and readable, read the text from `+0x5c` instead of the script record's `+8`.

**What FFXU does instead** (`native/ffx-unity-core/src/message_text.rs`, `shown_text`; no upstream change): the same choice, made when it expands each window's text. The native test is `a_window_shows_the_line_the_game_lays_out_not_the_scripts_last_one`.
