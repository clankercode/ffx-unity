# B608 mp-plugin-chat: multiplayer plugin: chat (party, region, world, DMs), its panel, bubbles over heads, Who, Block, history

Owner request 2026-12-23: two-stage FFX multiplayer for FFXU. Stage 1 extends the Lua mod API and the native layer with what a multiplayer plugin needs and lands into ffxu-dev; stage 2 is the bundled multiplayer mod (OFF by default in every build) on the long-lived branch lane/mp-plugin, joining rooms on the existing ffx-multiplayer relay (Co-op and Fiend Master first, then every feature). This lane is STAGE 2: the bundled multiplayer mod gains chat. STACKED: your branch starts at
lane/mp-plugin-presence (B605: Pose send/receive, avatars as remote figures, place names; it carries lane/mp-plugin,
B604: lobby, proto, room model, handover; and with it mp-net API 56, mp-bytes 57, mp-text-input 58, mp-field-read 59,
mp-figures 60). Both are still in review/fix: their code may change. Before each item after the first run
`git merge --no-edit lane/mp-plugin-presence`, then `git merge --no-edit lane/mp-plugin` (merge, never rebase; one at a
time). Never edit their files beyond the hook lines you own below; record defects or missing calls in notes and
REPORT.md (the lead routes them). Do not merge ffxu-dev (the lead resolves that in the upstream lanes).
LANE mp-plugin-chat (B608). Read first (main tree .scratch/mp-plan/, read only): PLAN.md 3.4 (stage 2 rules, protocol
rules: advertise a feature only once it works), mod.md 8 (Chat). The relay's contract /data/ff33-wt/mps-main/docs/protocol.md section 6
(6.1 Say, 6.3 Who and handles, 6.4 ChatSub and history, 6.5 spots, 6.6 limits, 6.7 refusals, 6.8 exactly once, 6.9
blocks and contacts) and the message tables near its lines 164-206 (Say 0x12, ChatSub 0x13, Who 0x14, Block 0x15; Said
0x95, ChatRefused 0x96, WhoList 0x97, ContactState 0x98, ChatHistoryDone 0x99). The desktop mod's design
/data/ff33-wt/mp-main/docs/design.md section 6 (lines 523-846: scopes, text policy, handles, history marks, spots,
limits, refusals, exactly once, blocks) and its "missed earlier" and boot-scoped chat state rules near line 1378 (read
to learn behaviour; that repo has NO licence: never copy its code or comments). Vectors /data/ff33-wt/mps-main/docs/chat-vectors.json:
messages (52), normalize (51), lookalikes, skeleton, handles, limits, and regions {by_place (349 entries, place index ->
region 0..26), names ([section, index] pairs into the game's macro dictionary)}. The vectors hold no game text (check
it, then either read them at test time through an env var FFXU_TEST_CHAT_VECTORS as MultiplayerPresenceTests.cs reads
FFXU_TEST_PRESENCE_VECTORS, or copy them into the test folder: say which and why). In your tree: docs/modding.md API 56
(ffxu.net: `features` 1 = chat; send/poll whole bodies; chat types pass through untouched), API 57 (ffxu.bytes), API 58
(text_input: on_submit, focus, max 256), API 4 (`ffxu.data.message("macro:macrodic", "<section>.<index>")` reads a
macro-dictionary line in the player's language: the region names come from there, never from our files), API 27
(`ffxu.places.name`); the plugin's unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/main.lua, lib/proto.lua, lib/room.lua, lib/lobby.lua, lib/pose.lua,
lib/place.lua, lib/avatars.lua and unity/FFXUnity/Assets/FFXU/Tests/EditMode/MultiplayerModTests.cs, MultiplayerPresenceTests.cs, FakeRelay.cs (copy their
load and fake-link patterns).
Owned paths: unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/lib/chat.lua, unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/lib/chat_ui.lua, unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/lib/regions.lua (new, each + Unity .meta), the hook lines
in unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/main.lua, lib/lobby.lua, lib/room.lua and lib/pose.lua (typing bit only) that wire them in (keep them small),
the chat part of unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/README.md, unity/FFXUnity/Assets/FFXU/Tests/EditMode/MultiplayerChatTests.cs (new + .meta). Keep out: everything under Runtime/ and
native/ (stage 1's: report gaps), other bundled mods, the other plugin lib files beyond hook lines.
The place index: API 65 `ffxu.state.place` (lane B609 mp-place) is being written beside you and is NOT in your tree.
Read it as `ffxu.state.place` when the mod's api allows and the field is present; until then the region is 0 (none) and
region chat is offered but greyed with "Region chat needs a newer FFXU" (one place in lib/regions.lua: the lead will
merge B609 later). Do not raise the mod's api above what your tree's ModManifest allows. Tests feed the place through
the fake state, so they do not wait for B609.
Items, in order, one commit each, test-first:
1. lib/chat.lua codec with ffxu.bytes: encode Say, ChatSub, Who, Block; decode Said, ChatRefused, WhoList, ContactState,
   ChatHistoryDone; the spot tail and the quick tail by their flags; every length and range rule of protocol.md 6 (text
   at most 1024 bytes on the wire and 200 scalars / 800 bytes by the limits table; spot |v| <= 100000; region 0..31;
   cid non-zero; `to` 0 except in a DM; a spot only in region scope). A message that breaks a rule is refused by the
   encoder and dropped by the decoder, never an error. Tests: every `messages` vector both ways, bit-exact; every
   `limits` case; `normalize`, `lookalikes`, `skeleton` and `handles` cases if they apply to what a client must do (say
   which ones the relay alone does and skip those, with the reason).
2. lib/regions.lua: region = by_place[place] (0 for none, out of range, or no place), integers only in our file (the
   by_place table and the names pairs as numbers; generate them from the vectors with a script in .scratch and say so in
   a comment, never by hand); a region's name = ffxu.data.message("macro:macrodic", section .. "." .. index) cleaned of
   tags, cached per language; nil, why without a game. Rules from design.md 6 / RegionTracker: the region holds through
   battles and loads (never 0 just because a battle started), changes only on a field place with a region. Tests: all
   349 by_place entries, battle and load holds, a place with region 0 keeps the last region, names read through a fake
   ffxu.data.message.
3. Connect with chat: the plugin asks ffxu.net.connect for features = 1 + 2 + 4 (chat, boot, handover) only once items
   1-4 work (until then keep 2 + 4); if Welcome grants no chat, chat is hidden and nothing chat is ever sent. ChatSub on
   join, on region change and on the player's listen settings (world on/off, region on/off, DMs from anyone / from the
   room); have_world/have_region from what we hold, scoped to the relay's boot id (a new boot drops the seen mids and
   cursors, design.md near 1378). History lines are marked, then ChatHistoryDone; exactly once by mid (6.8); a gap gives
   one system line "Earlier messages were missed." Tests through the fake link: the ChatSub bytes for each setting,
   history then live with no repeats across a resume and a reconnect, a new boot resets.
4. lib/chat_ui.lua: a chat window (ffxu.ui.window, FFXU's own style; bottom left by default, movable as windows are)
   with a scope switch (Party / Region / World / DM), the lines (handle in its relay colour, then the text; system lines
   dim; DMs marked), and a text_input (API 58) whose on_submit sends Say with a fresh cid; Enter opens it, Esc or an
   empty submit closes it; while it is open our Pose state carries the typing bit 64 (lib/pose.lua hook, one line).
   Refusals (ChatRefused reason + retry_ms) become one system line each with the reason in words (6.7), and the field
   keeps the text. At most 200 lines kept per scope. Tests: submit -> Say bytes; refusal -> line + kept text; typing bit
   set and cleared; caps.
5. Bubbles over heads: a Said line in party or region scope from a member whose figure is shown (lib/avatars.lua's
   figures) shows over that figure's head for 6 s (the newest one wins), and over our own leader for our own lines,
   through what API 60 offers (figure name text) or a window anchored at the figure's screen point if API 60 exposes one:
   read the API 60 docs and pick; if neither can draw it, record the API gap in REPORT.md and show the line in the chat
   window only. Tests: timing, newest wins, hidden figure shows none.
6. Who, Block, DMs, contacts: a "/who <prefix>" line or a Who button lists WhoList rows (handle, region name);
   "/dm <handle> <text>" or picking a row starts a DM; Block toggles from a row (Block 0x15) and is kept with ffxu.store;
   ContactState shows online/offline next to DM partners. Tests: the bytes for each, the stored block list, contact
   states.
7. Live check (if time remains; otherwise items_not_done): first `git merge --no-edit lane/mp-pair` (B607, tools only:
   tools/mp-pair.sh, its tests and docs/dev-tools.md lines; it passed review), then tools/mp-pair.sh --bot against a loopback relay
   (/data/ff33-wt/mps-main/target/release/ffx-multiplayer-server --bind 127.0.0.1:<free port> --handover) and ffxmp-bot (read --help for a
   chat option); our player says a party line and sees the bot's (or a second FFXU's) line; one picture of the chat
   window and one of a bubble, kept in .scratch and listed in REPORT.md. Never contact the public relay or any host but
   127.0.0.1.
README.md chat section: scopes, how to open chat, listen settings, Block, that chat history comes from the relay, and
that FFXU keeps no chat on disk except the block list.
Tests: tools/unity.sh check; tools/unity.sh test EditMode
"MultiplayerChat|MultiplayerPresence|MultiplayerMod|ModNet|ModBytes|ModTextInput|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"
(real class names; check with tools/check-test-filter.py). Lua budget: with 16 members and a 50-line history burst the
mod's frame handler stays under the per-frame mod budget (ModBudget.FreeSteps) with 10% headroom: measure and say.
Size: M. First edit within 15 tool calls; first commit (item 1) within 45 minutes.
