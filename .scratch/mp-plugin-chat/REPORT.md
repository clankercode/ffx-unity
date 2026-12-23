ready 0bf675f9e

# B608 mp-plugin-chat

Chat for the bundled multiplayer mod, merged with lane/mp-pair (presence, plugin, ffxu-dev d401445e7). Not reviewed yet.
Details, commands and step table: `sync-1.txt`.

## What is there

- `lib/chat.lua` (messages 0x12-0x15, 0x95-0x99, session, block list, settings), `lib/chat_ui.lua` (window with Party,
  Region, World, DM; Who, Block, DMs, bubbles), `lib/regions.lua` (region of the game's place); hooks in `main.lua`
- The mod asks for API 65. Another region counts after 1 s outside battles and loads
- Chat is a setting, off by default: the owner decides later
- Enter no longer opens the field: the game took the same press as its Confirm. `/` (or L, N, B) and "Write" open it

## Tests

- Whole filter on 0bf675f9e with a loopback relay: 615 passed, 0 failed, 0 skipped, exit 0
- Worst frame of all tests: 17,915 steps (limit 18,000). 16 members joining with 50 party + 50 world lines: 16,265

## Live

Two players built from this tree, own relay on 127.0.0.1, x-boss, hidden. Keys and mouse were X events sent to the
players' windows, not a hand on a keyboard. Connect, making and joining the room were function calls of `tools/mp-pair.sh`;
Chat was on through a changed default in the mod's copy.
Shown: party lines each way, a region line ("Besaid"), a DM, Who, Block and its undo, bubbles, Esc.
Pictures (not in git): `.scratch/mp-plugin-chat/live/sync1/`, `{1280,1920}-{remastered,classic}-{window-bubble,who}.png`.

## Not verified

- A real keyboard, a pad, an input method; turning Chat on in Settings by hand
- A region change, a battle or a load live: both players stayed in one room (tests only)
- World lines live; more than two players; chat with a desktop player
- One click on Block did nothing while the machine's load was over 300; later clicks worked. Cause not looked into

## For the lead

- The relay's document (6.10) says a region holds 3 s, and 0 is sent for a place of none. We do 1 s and keep the last region
- 85 steps are left under the limit in the worst flood test, which has no chat in it
- API gaps: `on_key` does not keep the key from the game; a mod is not told that its field lost the keys; no language
  getter; no tag over the own leader; tags of 24 letters; no call scrolls a window; `text_input` holds 256 units
- Blocks compare the whole handle in ASCII lower case: "Yuna#2" is not "Yuna"
- `mod.toml`'s description does not mention chat yet

Left in `.scratch/mp-plugin-chat/`: notes, scripts, test logs, the cited pictures.
