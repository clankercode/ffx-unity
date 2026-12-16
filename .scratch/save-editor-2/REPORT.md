ready 6abb730f0

# B484 save-editor-2: attributes (Lua API 39)

ffxu-dev `7f80f1b32` merged; `CurrentApi` 41; no events added.

## Writes (`ply_save`)
- HP, MP: `+0x1c`, `+0x20` u32; HP 0 refused, never above the maximum.
- Max HP, MP: bonus `+0x04`, `+0x08` u32, then `MsSetSaveParam`; 9,999/999 (99,999/9,999 with Break Limits), not below the grid.
- Eight stats: bonus `+0x0c`-`+0x13` u8, same routine; 1..255 (Evasion 0).
- AP: `+0x18` u32, total `+0x14` by `MsSaveAddAP`; 999,999,999, refused if it would level up.
- S.Lv: `+0x3b` u8; 0..99, refused if the AP already pays.
- Kills: `+0x54` u32; 99,999,999.
- Overdrive mode: bit `mode` of `+0x88` u32, counter `+0x60+2·mode` u16; last learned, in-use, starting stay.
- Overdrive in use: `+0x38` u8; learned modes only.
- Ability: `MsSetSaveCommand`; starting, Overdrive, grid-taught, last in tab stay.

A record the game would not work out (developer saves) keeps its values on an edit; an aeon's becomes the game's.

## API 39
`ffxu.save.stats`, `ffxu.save.abilities`; `ffxu.cheats.save_set_stat`, `save_set_ap`, `save_set_slv`, `save_set_kills`, `save_set_overdrive_mode`, `save_set_overdrive_current`, `save_set_learned`. In `docs/modding.md`.

## Failed first
Native 7/15 (floors, a learned mode, an id overflow); keep rule 15/1 (live run 1: a Strength edit took HP 4,420→520); EditMode: aeon modes table, separators, clipped toasts; press case 7,119 twice.

## Checks at 6abb730f0
clippy ok; native 948 passed, 0 failed, 2 ignored; built and installed; `FFXU compile ok`; EditMode brief filter 401/401; player built.

## Live, devsave 108, run 20261217-054629-78678: PASS
Strength 15→16, HP kept; HP −1/+1; max HP 520→620 (worn 4,520); Valefor 2,225 of 2,225; Delay Attack forgotten and learned again; 17 modes, 1 in use; after save and reload Strength 55, HP 4,420/4,520, ability kept.

## Stills for the lead (not read by me)
`.scratch/save-editor-2/stills/01-mods-cheats-off.png` to `11-after-reload.png`.

## Follow-ups
- An in-game load turns a tool-written record's before-gear values into what the game held (Strength 15→55, max HP 620→4,520); the boot load does not. Outside this lane.
- The self-check opens no Status page; Overdrive names are a fallback list; the Mods page is full (32 of 32).
- `.scratch/`: logs, stills, run scripts.

## Owner check
**Save Editor: party and aeon attributes** (B484). Cheat mods allowed: Esc › Mods › Save Editor › Party & Aeons: Attributes. Pick a character; step HP, a stat, AP or kills; click an ability to forget and relearn it. Wrong values get a toast. Triangle › Status shows them; they survive a save and reload.
