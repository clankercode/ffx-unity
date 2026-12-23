# B605 mp-plugin-presence: multiplayer plugin: presence (Pose send/receive), avatars as remote figures, place names

Owner request 2026-12-23: two-stage FFX multiplayer for FFXU (stage 1 = Lua API lanes that land into ffxu-dev; stage 2 = the
bundled multiplayer mod, OFF by default, on the long-lived branch lane/mp-plugin). This lane is STAGE 2, the second plugin
lane: players in the same room SEE each other. Milestone M1 (PLAN 3.2): two FFXU players see each other in a room, and a
desktop player too in a Wander room.
STACKED: your branch starts from ffxu-dev with lane/mp-plugin (B604: lobby, proto, room model, handover, announce; it
already carries mp-net API 56, mp-bytes API 57, mp-text-input API 58) and lane/mp-field-read (B599, API 59:
ffxu.state.leader yaw/speed/gait/model_id, ffxu.state.scene bits, scene_changed, ffxu.field.actors) and lane/mp-figures
(B600, API 60: ffxu.field.figure{model,name,color,visible}, f:pose{t,room,x,y,z,facing,speed,gait}, f:set, f:remove)
merged in. All three are still in review/fix: their code may change. Step 0 (before item 1): run
`git merge --no-edit lane/mp-plugin lane/mp-field-read lane/mp-figures` in your worktree if the lead's start did not
already (git log shows it). Conflicts will be in the shared hot files (ModManifest.cs, ModHost.cs, ModRuntime.cs,
docs/modding.md, maybe ModdingTests.cs): keep BOTH sides' lines in API order (56, 57, 58, 59, 60), CurrentApi = the
largest number, then tools/unity.sh check and the filter below must pass before item 1. Before each later item merge
those three branches again (merge, never rebase). Never edit their files beyond resolving a merge; record defects or
missing calls in your notes and REPORT.md (the lead routes them).
LANE mp-plugin-presence (B605). Read first (main tree .scratch/mp-plan/, read only): PLAN.md 3.4 (stage 2 rules, the
caps table, protocol rules) and 4.5 (BINDING peer rules), mod.md 3.1 (Presence), 3.2 (Avatars), 3.4 (Place names),
relay.md 7.1 (Pose layout, validity, tails); the vectors /data/ff33-wt/mps-main/docs/presence-vectors.json (6 cases,
9 decode_only; read at test time via an env var, or copy into the test folder only after checking it holds no game data:
say which); docs/modding.md API 59 and 60 sections in your tree; the plugin's unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/main.lua, lib/proto.lua,
lib/room.lua, lib/lobby.lua and unity/FFXUnity/Assets/FFXU/Tests/EditMode/MultiplayerModTests.cs + FakeRelay.cs (copy their load and fake-link patterns).
Owned paths: unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/lib/pose.lua, unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/lib/avatars.lua, unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/lib/place.lua (new, + Unity .meta), the hook lines in
unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/main.lua and unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/lib/lobby.lua and unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/lib/room.lua that wire them in (keep them small), the presence part of
unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/README.md, unity/FFXUnity/Assets/FFXU/Tests/EditMode/MultiplayerPresenceTests.cs (new, + .meta). Keep out: everything under Runtime/ (stage 1's: report
gaps), native/, other bundled mods, the other plugin lib files beyond hook lines.
BINDING peer rules (PLAN 4.5): advertise NO caps and NO caps2 bits (both bytes 0 in every Pose you send); Wander rooms
only with desktop players; drop channels 3, 9, 10. A typing flag (state bit 64) is allowed: it is a state bit, not a cap.
Items, in order, one commit each, test-first:
1. lib/pose.lua: encode/decode the Pose (channel 1, kind 1) with ffxu.bytes: base 29 bytes, the 6-byte avatar tail
   (model u16, gait f32), caps u8, possess slot u8 + key u16, caps2 u8; read each tail only when the payload is long
   enough (accepted 29/35/36/39/40 and longer, bytes past a complete tail ignored); validity: |x|,|y|,|z| <= 100000,
   |facing| <= 4 pi, speed 0..2000, all finite, gait -1 or 0..200 (larger capped, invalid read as -1); an invalid Pose is
   dropped, never an error. Tests: every case in presence-vectors.json decodes to its fields bit-exact and re-encodes
   byte for byte; every decode_only case decodes as written; our encoder always writes 40 bytes with caps = caps2 = 0.
2. Sender: one sticky Relay on channel 1 while in a room: 15 Hz while anything changed, 1 Hz keep-alive otherwise, in
   battle too. Fields: tick = ffxu.clock.ms() (u32 wrap), room = ffxu.state.room.id, x/y/z = ffxu.state.leader (game
   coordinates as they stand), facing = leader.yaw, speed = leader.speed * ffxu.state.speed (the desktop measures by the
   wall clock: API 59 docs), anim 0, state = ffxu.state.scene.bits (+64 while the player types in our window), model =
   our avatar key (item 3), gait = leader.gait. With no leader (no_player) send the state bits with the last position.
   While ffxu.state.paused send speed 0 and gait -1 (field-read review 2: leader.speed keeps its last value while the
   game is held, e.g. FFXU's Esc menu; the desktop measures by the wall clock and sends 0). room.id stays the OLD room
   for about 12 updates after loading sets; never treat it as the destination (peers hide us by the loading bit).
   Tests with an injected clock and a fake link: rates (15 Hz cap, 1 Hz keep-alive), change detection, the u32 wrap,
   sticky flag set, nothing sent outside a room.
3. lib/avatars.lua: per remote member one ffxu.field.figure: model from the member's Pose model key when it is 1..7,
   else the auto rule (mod.md 3.2: join index % 7 + 1 over non-spectators in join order; also what we send as our own
   key unless the player picked one in the lobby: add an "Avatar: Auto / Tidus .. Rikku" row, saved with ffxu.store);
   name = the member's relay name, colour = the member's relay colour. Feed each valid received Pose to f:pose{t = tick,
   room, x, y, z, facing, speed, gait}. Show the figure only while the member's room equals ours and the member's
   state has none of battle 1, loading 16, no_player 32 (hide, do not remove, otherwise); remove it on MemberLeft,
   kick, our own leave, room closed, link drop, mod stop. Members never seen in a Pose get no figure. Bounded per-frame
   work (8 members). Tests through the fake link and a fake ffxu.field.figure that records calls (or the real API 60
   test seam if mp-figures has one: read RemoteFigureApiTests.cs).
4. lib/place.lua: channel 2 kind 10 PLACE {u8 10, u16 room, str16 name (cut to 96 bytes UTF-8 on a letter boundary)},
   sent once on joining and on each room change (ffxu.state.room.name; room_enter event); received ones are display only
   (never gate anything). The lobby's member rows show each member's place name and a "here" mark when in our room.
   Tests: encode/decode, the 96-byte cut on a multi-byte letter, sent on room change only, malformed input dropped.
5. Live check (if time remains; otherwise items_not_done): loopback relay (/data/ff33-wt/mps-main/target/release/
   ffx-multiplayer-server --bind 127.0.0.1:<free port> --handover) and ffxmp-bot from the same folder with
   --presence-sim --room <the devsave's room id> --center <a point near the devsave's start> (read --help), creating or
   joining a Wander room; one player through tools/xleft.sh (x-left first, --host x-boss if busy) with your run folder,
   --net-relay to the loopback relay, --allow-network-mods and a COPY of the mod with enabled = true in the run's data
   folder (the recipe in lane/mp-plugin's .scratch/mp-plugin/live/live.sh; never edit the tree's mod.toml); the player
   joins, the bot's figure walks its circle in the player's room, and the bot's JSON output shows our Poses arriving
   (decode one and check room, position and caps = 0). Stop relay, bot and player by exact PID. One picture with the
   bot's figure and name tag, kept in .scratch and listed in REPORT.md. This is mp-pair's first PASS, done by hand.
README.md presence section: what is sent and how often, what is shown, the avatar choice, that no caps are advertised.
Tests: tools/unity.sh check; tools/unity.sh test EditMode
"MultiplayerPresence|MultiplayerMod|RemoteFigure|ModFieldRead|ModNet|ModBytes|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"
(real class names; check with tools/check-test-filter.py). Lua budget: with 8 members the mod's frame handler (lobby +
presence) stays under 1 ms mean (measure with the mod budget counters; say the box).
First edit within 15 tool calls (step 0's merge counts as setup, not an edit); first commit (item 1) within 45 minutes.
