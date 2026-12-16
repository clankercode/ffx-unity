ready 6db959750

## B411 auto-battle-results: the results go on by themselves in auto battle

**Cause.** Nothing advanced the results without a press. The game's results controller (`TkBtlEndCtrl`,
`upstream/ffx-rust/crates/ffx-menu/src/tk.rs:27471-27860`) reads Confirm only in its own waits: 0xc (AP count), 0xe
(AP and level-up page), 0x13 (gil panel), 0x18 (gil count), 0x1a (closing).

**Fix.** Settings › Game has the row "Skip battle results in auto battle" (default On, with a description line). With
auto battle on (`s.Boosters.AutoBattle`) and the row On, Confirm is tapped at those waits **at once**; the game's own
fades stay (about 126 game updates, 2.1 s at ×1). The taps use B402's one step/tap seam (`EmptyResultsSkip.Step`),
not a second tapper.
- 9461bac7d: red tests and stubs.
- bac5eb647: the rule (`AutoBattleResultsSkip.Taps`), the row, `--auto-battle-results=on|off`, the view.
- 6db959750: self-test modes `--rlf-mode=auto|autooff` for the live check, `docs/dev-tools.md`.

**Not taken for the player.** With the equipment full nothing is tapped from the gil count on, so the exchange
(0x1c-0x2b) and its choice stay the player's. The controller has no state that asks about an Overdrive mode or a key
item (battle message cues, `ffx-battle/src/process.rs:196-205`, and the story), and nothing is sent while the results
are closed, so what a story battle scripts around them is untouched. Off, or auto battle off: no tap.

**Failed first.** `AutoBattleResultsSkipTests` on the stub: 10 of 12 failed (`.scratch/unity-EditMode.Ou0gtm9S.xml`).

**Checks.**
- `tools/unity.sh check`: ok (15 projects, 47 s).
- Brief's EditMode filter: 191/191 (`logs/test-c.log`); this lane's 12/12; stepping allocates 0 B.
- Live, x-left, windowed `--exclusive`, developer save 7, battle 6,0,0, the asked `FFXU_XLEFT_DIR`:
  - Row On, ×1/×2/×4: PASS 3/3; tapped at 0xc 0xe 0x18 0x1a, open 126/129/125 game updates (2.09/1.13/0.72 s);
    items dropped in every battle (`items=2`), battle 3 also `gear=1, levelUp=1` (`logs/live-run1-auto-on.log`).
  - Row Off, ×2: PASS 3/3; no tap from the skip, the results waited at 0xe for 6 s until tapped
    (`logs/live-run2-auto-off.log`).
  - Both: 0 exceptions, log-scan ok.

**Lua.** Nothing exposed: the rule is a pure function of the game's results state; B432's mod drives F4, which this
lane only reads, so either can land first.

**Not checked live.** The equipment-full stop, a story battle, an unfocused window. A run that ends itself or loads a
developer save has the row Off unless asked.

**Left in `.scratch/`.** `logs/` (the evidence above) and the red and green XMLs. x-left's run folders are cleaned;
its player (6db959750) stays synced.
