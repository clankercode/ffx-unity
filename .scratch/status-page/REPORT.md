ready bd5d7f44

## Readers & data
Read-only observer (`status_overdrive.rs`) exported via `ffxu_status_state` (`FXST` v1) and `ffxu_overdrive_menu_state` (`FXOL` v1). Lock-free zero-alloc while `MENU_MAIN_MASK` bits 6 (`TkMenuCtrlStatus`) and 21 (`TkMenuCtrlLimit`) are clear; never writes guest memory (B29).
- **Status:** HP/MP/base, effective + level-free base stats (`chr_ability_map`), gear % boosts (`A_ABILITY +0x55/+0x56`), AP/total/`MsGetNextAP`/S.Lv, Overdrive gauge/mode, elements (`Weak>Absorb>Immune>Resist`), armour resistances (`status_resist[25]`, extra), active/auto/SOS statuses, gear + auto-abilities, learned counts (`STATUS_ROM`), Confirm sub-pages 0–4, `menu1`/`status_txt`/`COMMAND` names.
- **Overdrive:** `TkMenuCtrlLimit` focus (`Bar`/`OverdrivesList`/`ModesList`), 2 tabs, 17 modes (`MN2_OVERDRIVE_ORDER`) with learned/selected/learnable flags, `game_list_index`, remaining (`ply_save +0x60`) vs initial (`ply_save.bin +0x60` via `ffx-import`), `menu1` names/help, Overdrives (Yuna Aeons `8..15`, Kimahri Ronso Rages), `COMMAND` category, help.

## Pages, inputs & Lua-first
- **Pages:** `StatusPage` & `OverdrivePage` (`IFieldMenuPage`, `Rows => null`, `StripHost` for B150 strip); `FieldMenuView.cs`, `FieldMenuPage.cs`, `Ui.cs` untouched.
- **Looks & layout:** Remastered teal + Classic PS2 navy (`.so-classic` fixes B150 follow-up 3, no teal leftovers); compact mode (`<=760p/1100w`), scrollable Status right column & Overdrive grid (`ScrollTo`) prevent clipping 4:3–21:9, 720p–4K.
- **Inputs (B29):** Keyboard/pad/mouse; learned mode clicks drive FFX via `OverdriveDriver` (2-col taps + Confirm, player yield, `ClearTap`, B29 gating); unlearned clicks inspect help/progress; hover CSS-only; Back matches FFX.
- **Lua-first:** Static tables in `StatusOverdriveTheme.cs` (C# as `FieldMenu` pages are C# UI Toolkit views without a Lua bridge).

## Checks, pictures, cost & sweep
- **Cases (`--selftest-status-page`):** `devsave=7` PASS; `devsave=95` PASS at 720p, 1080p, 4:3 `1024×768`, 21:9 `1720×720` — live mode switch (`0->2` Auron, `13->2` Rikku, restored), sub-pages, Yuna (6 Aeons), Kimahri (5/17 modes, 10 techs), both looks, Items unaffected, 0 exceptions.
- **Pictures:** `.scratch/status-page/shots-720p/` & `shots-1080p/` (01–06 each; visually checked).
- **Cost (`x-left --exclusive --fresh`, 1080p):** shut `0.0000ms` (1499f); Status `0.0063ms` mean (`0.0164ms` p95, `0.0196ms` p99); Overdrive `0.0133ms` mean (`0.0277ms` p95, `0.0342ms` p99). `GPU during the run: others 0.1% on average, 0.5% at most (12:56:09 gnome-shell:0.5), over 19 samples; GPU busy 47% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 31% at most`.
- **Sweep (`7 15 27`):** `3/3 PASS`, 3 exact matches, median/worst RGB diff `6.895 / 9.289`.

## Tests & files
- Native: `clippy` (0 warnings), `test` (389 unit + 7 integration, 0 skipped), `build linux`, `install-unity linux`.
- Unity: `check`, EditMode `"FieldMenu|StatusPage|OverdrivePage|PartyPicker|StatusOverdrive"` (64/64), `build linux64`, `check-privacy.py` clean.
- Review: 10 findings fixed (`ebb116ea`), armor ATK hidden (`fc2974d5`); merged `ffxu-dev` (`73ed237a`). 30 files changed; 0 shared UI files edited.

## Owner-check
Open Triangle › Status & Overdrive (Remastered & Classic, 720p/1080p): switch members, verify stats+bonuses, elements, statuses/immunities, gear, sub-pages, 17 modes + progress bars, and click a learned mode to confirm in-game selection changes; or run `--selftest-status-page --devsave=95 --language=en --assume-focus --mute`.

## `.scratch/status-page/` leftovers
`BRIEF.md`, `CONTINUE.md`, `PROMPT.md`, `REPORT.md`, `shots-720p/`, `shots-1080p/`.
