ready 650da250a

# B608 mp-plugin-chat

Chat for the bundled multiplayer mod, merged with lane/mp-pair (presence, plugin, ffxu-dev d401445e7). Not reviewed yet.
Details, commands and step table: `sync-1.txt`.

## What is there

- `lib/chat.lua` (messages 0x12-0x15, 0x95-0x99, session, block list, settings), `lib/chat_ui.lua` (window with Party,
  Region, World, DM; Who, Block, DMs, bubbles), `lib/regions.lua` (region of the game's place); hooks in `main.lua`
- The mod asks for API 65. A region counts after 3 s outside battles and loads, and so does "none", which sends 0
  (relay document 6.10). In no region, the Region tab says why nothing can be said
- "Write to them" and "Block" stand under the Who list from the start, grey until somebody is picked
- Chat is a setting, off by default: the owner decides later
- Enter no longer opens the field: the game took the same press as its Confirm. `/` (or L, N, B) and "Write" open it

## Tests

- Whole filter on 650da250a with a loopback relay: 617 passed, 0 failed, 0 skipped, exit 0
- Worst frame of all tests: 17,915 steps (limit 18,000). 16 members joining with 50 party + 50 world lines: 16,265

## Live

Before 650da250a, whose changes have tests only: two players built from this tree, own relay on 127.0.0.1, x-boss, hidden. Keys and mouse were X events sent to the
players' windows, not a hand on a keyboard. Connect, making and joining the room were function calls of `tools/mp-pair.sh`;
Chat was on through a changed default in the mod's copy.
Shown: party lines each way, a region line ("Besaid"), a DM, Who, Block and its undo, bubbles, Esc.
Pictures (not in git): `.scratch/mp-plugin-chat/live/sync1/`, `{1280,1920}-{remastered,classic}-{window-bubble,who}.png`.

## Not verified

- A real keyboard, a pad, an input method; turning Chat on in Settings by hand
- A region change, a battle or a load live: both players stayed in one room (tests only)
- World lines live; more than two players; chat with a desktop player
- The changes of the last commit in a player: the 3 s, the Region tab in no region, the grey buttons under the Who list
  (the four `*-who.png` pictures are older and show the list without them)
- The one click on Block that did nothing (load around 300): most likely it hit the row, which the pick was to move away;
  no log proves it. `sync-1.txt`, 6

## For the lead

- 85 steps are left under the limit in the worst flood test, which has no chat in it
- API gaps: `on_key` does not keep the key from the game; a mod is not told that its field lost the keys; no language
  getter; no tag over the own leader; tags of 24 letters; no call scrolls a window; `text_input` holds 256 units
- Blocks compare the whole handle in ASCII lower case: "Yuna#2" is not "Yuna"

Left in `.scratch/mp-plugin-chat/`: notes, scripts, test logs, the cited pictures.
