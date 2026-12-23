ready 74129e049

# B608 mp-plugin-chat

Stacked on lane/mp-plugin-presence, lane/mp-plugin and lane/mp-pair (all merged in). The sha above is the last code commit.

## Decide first: chat is off by default

The brief has connect always ask for features 1+2+4. It asks for 2+4, and for 1 (chat) only when the setting "Chat" is on
(default off). Reason: `MultiplayerModTests.cs` line 740 (lane/mp-plugin's file, not mine to edit) asserts `6u`.
To get the brief's behaviour, change these together:
- `lib/chat.lua`: `default = true` for the `chat` setting
- `MultiplayerModTests.cs` line 740: `6u` to `7u`
- `MultiplayerChatTests.cs`: `ChatIsAskedForOnlyWhenThePlayerTurnedItOn`
- the mod's `README.md`: "Off until you turn it on"

## What is there

- `lib/chat.lua`: codec for 0x12-0x15 and 0x95-0x99, session state, block list, settings
- `lib/regions.lua`: regions for region chat
- `lib/chat_ui.lua`: window with Party / Region / World / DM tabs, unread counts, pages, refusal texts, Who list,
  block, contacts, and /who /dm /block /unblock. Key `/` (else L, N, B)
- bubbles: a line shows in the figure's name tag for 6 s, cut to 24 letters
- hooks in `main.lua` and the other owned files; README section "Chat"

## Tests

- Brief's filter on 74129e049: exit 0, 585 tests, 569 passed, 0 failed, 16 skipped (no relay binary, TLS peer, or relay
  and presence vectors set). Result: `.scratch/unity-EditMode.SjYhzWf7.xml`. 44 tests are new (MultiplayerChatTests)
- `tools/unity.sh check`: "FFXU compile ok"
- Frame budget, 16 members with 50 party + 50 world history lines: at most 16,177 steps (brief: 18,000; free: 20,000)

## Live check

x-left, own relay on 127.0.0.1, `tools/mp-pair.sh --bot --shot`: exit 0, PASS. That PASS does not cover chat; the logs
and pictures do. Our two party lines reached the bot; its lines, its bubble and both Who rows showed in our player.
Run folder: `.scratch/mp-pair/runs/20261223-182423-2444920`. Pictures (not in git), in `.scratch/mp-plugin-chat/live/`:
- `chat-window.png`: the window with both players' lines
- `bubble-and-who.png`: a bubble over the bot, and the Who list

The player was lane/mp-plugin-presence's 16:25 build, older than some Runtime commits here. The mod was a copy with Chat
on and a small driver calling the window's functions; nobody pressed keys.

## Not done

- Features 1+2+4 always asked for (see the top)
- Region chat: grey here, "Region chat needs a newer FFXU". It needs `ffxu.state.place` (API 65; this tree has 60)
- No bubble over our own leader: figures offer no tag there

## Not verified

- Region chat and region names with a real place
- A player built from this tree; real key, mouse and pad input
- DMs, Block and contact states against a real relay (fake link only); World lines live
- Two FFXU players chatting (the other side was the bot)

## For the lead: missing in the API

- no language getter; Enter cannot be bound as a key
- a mod is not told when a text field loses the keys (Esc)
- figures: no screen point, no longer tag text, no tag over the own leader
- `text_input` holds 256 units, so 200 emoji cannot be typed
- no call scrolls a window's body

## Known limits

- Blocks compare the whole handle in ASCII lower case: "Yuna#2" is not "Yuna", and look-alike letters are not matched
