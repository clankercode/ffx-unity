review status-page: land with follow-ups
7cf26cf6 (reviewed lane head bd5d7f44 / report 23078689, plus 1 review fix)

## Findings and fixes

1. FIXED 7cf26cf6 — a double click sent two taps to the game (rule B29, inputs).
   `StatusDriver` (OverdriveDriver.cs, StatusDriver class) re-armed a new Confirm or Cancel while the last
   tap was still pending or settling. The Status and Overdrive footer buttons are plain `Button`s, which fire
   on both clicks of a double click. Results:
   - A double click on Back in a Status sub-page went sub-page → main → closed Status.
   - A double click on "Abilities ›" skipped a page.
   - In `OverdriveDriver.RequestCancel`, a slow second click on Back after focus had left the list sent a
     second Cancel, which closed the Overdrive page.
   Both drivers now refuse a new request while one is pending or settling, or within `CommitHoldSeconds`
   (1 s) of the last one accepted. This is the rule the landed `AbilitiesDriver` uses (shop B102 had the
   same class of bug). Test `StatusOverdrivePageTests.DoubleOrFastClicksSendOneTapNotTwo` fails before the
   fix ("second click while the first is pending") and passes after it.

## Checked, no defect

- B29, nothing written to the game. `status_overdrive.rs` reads only through `battle::Overlay`, so any
  write from shared helpers lands in a private page copy. `classic.rs`, `game.rs` and `ffx-import` only
  add a kernel read (`ply_save.bin` +0x60) and held buffers. The only path to the game is
  `host.TapUpdates` with Up/Down/Left/Right/Confirm/Cancel. That path is gated on the page being open,
  the MainMask bit, not in battle, no map load or room change, no save screen, no Esc menu, no capture,
  map or overlay, and it stops when the player presses anything. Owned taps are cleared when the page
  closes or is blocked. A member change (L1/R1) mid-walk cancels the goal. Unlearned mode clicks only show
  the mode's help.
- Numbers, checked against upstream ffx-rust:
  - Effective stats: `ply_save +0x2f..+0x36`.
  - Base stats: `chr_ability_map`, with the `MsSetSaveParam` clamps (HP 9999/99999, MP 999/9999, Luck from 0).
  - Gear % boosts: `A_ABILITY +0x55` amount and `+0x56` mask.
  - Elements: `+0x11..+0x15` (strike, absorb, immune, halve, weak; damage.rs `+0x5d9..+0x5dd`); bits
    Fire 1, Ice 2, Thunder 4, Water 8, Holy 0x10.
  - Status resistances: `+0x3c` ×25, saturating as in `add_auto_ability`.
  - Next S.Lv: `MsGetNextAP`, with the >100 branch.
  - Overdrive modes: `MN2_OVERDRIVE_ORDER` (17 modes). Learned mask is `+0x88`. Counters at `+0x60[k]`
    count down to 0 (`MsLimitTypeExpGet`), so done = initial (`ply_save.bin`) − remaining is right.
    Learnable only for members up to 6.
  - Kimahri shows Ronso Rages (live 5/17 modes, 10 techs). Yuna shows Aeons (8..15 joined; live 6).
    Aeons show no modes.
- Bounds:
  - Member position is clamped to the list count; member ids of 18 or more are refused.
  - Mode ids above 16 are skipped; list loops are capped at 20 modes and 32 techs.
  - Text reads are capped at 256 bytes; the STATUS_ROM scan is capped at 512.
  - The C# parsers check every count and length.
  - The only division is guarded (req > 0, and not 0xffff).
- Cost:
  - Shut: the native observer stops at one `u32` mask read; `Pump`/`Render` return before doing anything.
  - Open: `Present` rebuilds the model and strings only when `ChangeKey` changes. Class toggles are
    `EnableInClassList` on a fixed set of pre-built cards, and there is no tree rebuild. Wire byte arrays
    are reused when unchanged.
  - I did not re-run the lane's x-left benchmark (shut 0.0000 ms; open 0.0063 / 0.0133 ms mean).
- Inputs: hover is CSS-only. Card clicks are left button with `clickCount ≤ 1`. Back goes list → bar
  → closes the page, as the game does. L1/R1 follow the game's member flip.
- Layout:
  - Lane pictures `shots-720p` and `shots-1080p` (01–06) checked by eye. Classic is navy, not teal
    (B150 follow-up 3 fixed). Nothing clips under the member strip at 720p.
  - The lane's live run covered 4:3 (1024×768) and 21:9 (1720×720); I did not retake those.
- Other pages: `FieldMenuView.cs`, `FieldMenuPage.cs` and `Ui.cs` are not in the diff (73ed237a..HEAD).
  `FieldMenuPagesTests`:
  - The row-based Status/Overdrive asserts are replaced by bit, title and `Rows == null` asserts.
  - The shared MemberPage behaviour is now tested on a dummy page.
  - The Drives test now uses ConfigPage.
  - Coverage of shared code is unchanged.

## Checks (numbers)

- `tools/native.sh clippy`: clean. `test`: 396 passed / 0 failed / 3 ignored. `build linux`: OK.
  `install-unity linux`: OK.
- `tools/unity.sh check`: OK.
- EditMode `FieldMenu|StatusPage|OverdrivePage|PartyPicker|StatusOverdrive`:
  - Before the fix: 64/64.
  - After the fix: 65/65 (+1 new test).
  - Red run before the fix: 7/8 in StatusOverdrivePageTests.
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches, 3/3 within 12/255, median/worst mean
  RGB difference 6.898 / 9.485.
- Live `--selftest-status-page --devsave=95 --language=en --assume-focus --mute`, headless on x-left at
  1920×1080, player built at 7cf26cf6: PASS.
  - Status shows Rikku, then Auron; sub-page 0 has 6 commands.
  - Overdrive was checked in Classic and Remastered, with the look restored.
  - The mode switch on Auron (0 → 2) was made through the game's own inputs, verified in the live save,
    then restored.
  - Yuna showed 6 Aeons; Kimahri showed 5/17 modes and 10 techs.
  - Items still opens.
  - 0 exceptions.

## Follow-ups (not blocking)

1. The live run checks Classic only for the CSS class and a picture. A pixel check that Classic has no
   teal would catch regressions.
2. The self-test never clicks a footer button twice, so the new hold has only an EditMode test. A live
   double-click step in `--selftest-status-page` would cover it.
3. Mode-learning thresholds come from the "us" `ply_save.bin` for every language. They are the same
   numbers, but if a localized kernel ever differs, read the language's own.
4. Status, Overdrive, Abilities, Equipment and Items now each have a near-copy of a tap driver with the same
   settle/hold rules. One shared tap gate would keep the next fix of this kind in one place.
