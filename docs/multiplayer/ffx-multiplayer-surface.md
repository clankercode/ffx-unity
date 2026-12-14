# ffx-multiplayer: the surface a compatible client implements

FFXU's multiplayer seams (design section 2a, "Later goals") must integrate with `ffx-multiplayer`, not become a
second, incompatible system. Its chief tells us when the surface grows. This file records what we were told and
where the specs live. It's a reading list for the future multiplayer lane, not a commitment. Nothing here is built
yet.

## 2026-12-03 round-up

**Stable:**
- **The wire contract:** the relay's `docs/protocol.md` (the `ffx-multiplayer-server` project).
  - Length-prefixed binary frames, at most 1 MiB.
  - Hello/Welcome; rooms with codes and passwords; Relay with sticky, log and echo flags; a total order per room.
- **Channels:**
  - 1 presence (poses at 15 Hz);
  - 2 world;
  - 3 battle (lockstep: BattleStart, Ready, Go, Cmd, Hash, Seat, Dropped, Rally);
  - 4 fiends;
  - 5 chat (room only);
  - 6 UI;
  - 7 scene mirror (39-byte actor rows).
- **Battle payloads:** the mod's `BattleSync.Pure.cs` and `BattleCmd.Pure.cs`, and its design.md sections
  3.6-3.10. In review.

**Designed or in design** (the chief will say when each is final):
1. **Protocol 2:** reconnect and resume (a resume token in Hello, a 30 s grace, counted frames with acks, ResumeDone).
2. **A WebSocket listener on the relay:** one binary message per frame body, subprotocol `ffxmp.v2`, auth in band.
   Raw TCP stays.
3. **Chat:**
   - world, region, room and DM scopes;
   - speech bubbles above the speaker's head;
   - a chat panel and controller quick-chat;
   - a server-wide presence directory.
4. **Minimap blips:** other players, fiends and pings on the field minimap; a new Ping message.

## What this means for FFXU now

- **Lane B12's minimap and room map:** keep the marker layer open to markers from outside the game, such as other
  players, pings and remote fiends, with their own icon and colour. Nothing multiplayer is built yet.
- **Lane B10's battle UI and lane B13's text:** speech bubbles and a chat panel later reuse FFXU's text and
  world-anchored UI. No work now.
- When a multiplayer lane starts, it reads the specs above at their then-current versions.

## 2026-12-04 update

- **The relay's WebSocket transport is merged** (relay main `6e09755`; it was only designed when this section was
  first written): the same binary protocol, v1 and protocol 2 with resume, over RFC 6455 binary frames on the same
  port, where the first bytes `GET ` select WebSocket. Spec: the relay's `docs/protocol.md` §1.1; conformance:
  `docs/ws-conformance.md`. A session resumes across transports (TCP to WebSocket and back), and that's tested. The
  production URL `wss://relay.ffx.xk.io/ffxmp` is not live yet (no tunnel). FFXU needs nothing new: desktop and
  native clients keep raw TCP on port 33333, unchanged; WebSocket only if FFXU ever targets WebGL or must pass a
  proxy. The design: `notes/mp-ws/design.md` in ff33's notes.
  - **If FFXU ever targets WebGL:** `wss://<relay-host>/ffxmp`, subprotocol `ffxmp.v1` or `ffxmp.v2`, and one binary
    message per frame body. Section 2 of that design has the rules.
  - **Also, from the exe-wasm-conversion session's relay of the same design:** TLS at Caddy on port 443, while
    port 33333 tells TCP and WebSocket apart. Hello.proto must match the subprotocol. Auth and resume happen in
    band only. After a fatal Error frame, the relay closes with code 4000 plus the ErrorCode. Messages are at most
    1 MiB, and there's an Origin allow-list.
  - **A WebSocket client:** offers `ffxmp.v1` now (and `ffxmp.v2` once protocol 2 ships), keeps a dead-man timer
    of at least 10 s, and decides resume from in-band frames only (section 8, Q5).
  - Hosting is the owner's decision. Questions go to ffx-multiplayer directly.
- **A new ErrorCode 13, `bad_origin`.** TCP clients never receive it, but a client decodes it as a known code.
- **Protocol 2 (resume after a drop) is the part a client must implement:**
  - counted frames, Ack, ResumeDone and Bye;
  - a 30 s grace.

  It comes in the netlab spec, which the chief sends when it lands.

## 2026-12-04: protocol 2 spec final (designed, not merged)

ffx-multiplayer reports the network lab and protocol 2 (resume after a drop) spec is final: ff33's
`notes/mp-netlab/spec.md`. Lanes are starting; nothing is merged yet. A future FFXU client implements its §3
(the wire table in §3.2, the counted frames in §3.3) and §4.1-4.3 (client link, session, one paused clock).

- **Negotiation.** `Hello.proto = 2`. An older relay answers `Error {bad_proto}`: reconnect at once with
  `proto = 1` and remember that for the server address until restart. Rooms never mix versions: a JoinRoom from the
  other version gets `not_allowed`.
- **New messages.**
  - Client: Resume `0x0E` (proto, player id, 16-byte token, rx), Ack `0x0F`, Bye `0x10`, ReportLink `0x11`.
  - Server: Welcome v2 adds the token and `grace_ms`; Resumed `0x8F`, ResumeDone `0x90`, ResumeFailed `0x91` (reasons
    1 unknown, 2 expired, 3 backlog_lost, 4 bad_count, 5 kicked), Ack `0x92`, MemberLink `0x93`, LinkTable `0x94`.
  - All little-endian and packed. After ResumeFailed the connection stays open: send a fresh Hello.
- **Counted frames.** Only the room stream is counted, per peer, from 1, spanning rooms, with no index on the wire.
  The exact counted/uncounted table is §3.3. The server counts a frame even when it refuses it.
- **Timers.** A 30 s grace window. A 5 s dead-link timer for native clients (WebSocket clients keep at least 10 s).
- **MemberLeft** gains reason 5, `link_lost`: show it as "lost connection".
- **An "away" link state (§3.13).** ReportLink gains a flags byte, and MemberLink gains state 3, `away`. The
  browser sets it for hidden tabs. A desktop client never sends it but must decode it, e.g. to show a member as
  away.
- **Token.** Issued once in Welcome, never rotated, held in memory only, compared in constant time. The player id is
  guessable and is never the credential.
- **Golden encodings** will be in the relay repo's `docs/proto2-vectors.json` once its lane P0 lands. A client's
  codec tests check against that file. v1 stays byte-identical.

Nothing changes in FFXU now: no multiplayer lane is planned yet. When one starts, it reads the spec at its
then-current version and the vectors file.

## 2026-12-04: battle sync rounds 1-5 merged

ffx-multiplayer merged battle sync rounds 1-5 into the mod's main branch (`a455838`). The wire is unchanged. A
compatible client must match this behaviour (the mod's design.md, sections 3.6-3.10, on main):

- **The load barrier.** The host's load barrier releases every player who has left, whether or not they held a seat.
- **Seats move only on a real departure:** a MemberLeft, or a Dropped scoped to the battle. A HostChanged on its
  own moves nothing.
- **A guest waits 10 s** for the ordered Seat of each departed seat holder.

**Next, in design:** host transfer becomes a handshake. The host offers, the candidate confirms its state, then the
host commits or cancels. The chief sends the spec when it's written.

## 2026-12-04: chat spec final (designed, not merged)

ffx-multiplayer reports the chat spec is final: ff33's `notes/mp-chat/design.md`. Its sections 1-3 cover the wire,
section 2 the text policy and section 9 speech bubbles. Lanes are queued; nothing is merged yet. What a compatible
client implements:

- **Protocol 2 handshake, amendment A1** (also in the netlab spec, section 3.2).
  - Hello v2 is the v1 fields plus `features u32` (bit 0: CHAT).
  - Welcome v2 is the v1 fields plus `token[16]`, `grace_ms u32`, `features u32` and `handle str` (a unique name
    the server assigns).
  - Protocol-1 clients keep working, without chat.
- **New frames**, sent only to connections that negotiated CHAT.
  - Client to server: Say `0x12`, ChatSub `0x13`, Who `0x14`, Block `0x15`, Admin `0x16` (optional).
  - Server to client: Said `0x95`, ChatRefused `0x96`, WhoList `0x97`, ContactState `0x98`, ChatHistoryDone
    `0x99`, AdminDone `0x9A`.
- **Scopes:** Party (the co-op room), Region (a u8 id from the live place index), World and DM.
- **Bubbles.** A party member's bubble anchors at their live pose plus head height. A Region line may carry a
  spot (a room u16 plus x, y, z); the relay forwards it only to players in the same FFX room.
- **Text:** at most 200 characters and 800 bytes, normalised by the server. Bit 6 of a pose's `state` means
  "typing".
- **Golden encodings:** `docs/chat-vectors.json` on the relay's `chat` branch, committed at `71f2861` (not merged).
  The same commit adds `docs/protocol.md` section 6, "Chat". The file has:
  - 52 golden bodies;
  - text-policy cases;
  - skeleton and handle cases;
  - a `regions` array mapping place index to region id, added in a small follow-up commit.

  **Final:** branch `chat` at `016a80b`, `docs/chat-vectors.json` sha1 `9523f9d2d2bebc1de1cc25b0d8f806652860f933`
  (protocol.md section 6.10). `regions` holds:
  - `by_place`: 349 place indexes, each mapped to a region id;
  - `names`: 27 `[macrodic section, index]` pairs. Each client reads the names from its own install, so no game
    text is in the file.

  **Update (2026-12-04):** branch `chat` at `44be225`, sha1 `0eaf5b6db85608e9c016fc05b20b898d83e9732d` (replaces
  the one above). One look-alike key changed: ϲ (U+03F2) now folds to ς (U+03C2), because NFKD runs first. There's
  a new `every_lookalike_letter` skeleton vector. Nothing else changed.

  **ffx-wasm's browser chat** is merged (`merge-perf1` at `3a6ab2b`) and byte-exact against these vectors; its live
  relay smoke waits for the WebSocket relay with resume. Their parity list for a second client:
  - frames 0x12–0x16 and 0x95–0x9A;
  - the section 6.6 text policy, with the NFKD look-alike skeleton;
  - regions by place id only, with names from the client's own text;
  - ListRooms and Who are counted, Admin is not, and Admin is never resent after a resume;
  - `grace_ms` 0 means a fresh Hello.

  **Presence Pose vectors** (channel 1): relay `proto2-contract` at `60db22e`, `docs/presence-vectors.json` (sha1
  begins `9ee09a90`). Six encode cases (the 29-byte base and the 35-byte avatar tail) and nine reader-rule cases
  (a partial tail, the gait cap at 200, NaN and range rejects). The browser seat implements this layout first
  (Wander mode is presence only).

  **ffx-wasm's browser Wander seat** is merged (`merge-perf1` at `6f57561`): opt-in and draw-only, with no game
  writes, and live against `ffxmp-bot --presence-sim` (179 poses decoded). Their parity list for a second client:
  - a Pose at 15 Hz, counted in simulation updates: send the 29-byte base, accept the 35-byte avatar tail, and apply
    the reader rules;
  - take a seat only when `RoomJoined.mode` is 4 (Wander), after `ReplayDone`. In any other mode, leave and rejoin as
    a spectator (a host just leaves). On `room_full`, stay in the lobby;
  - bound role changes, so a mode that flips back and forth doesn't churn;
  - never decide admission from `RoomList`.

  **ffx-multiplayer's avatars** (mod `main` at `4d76e39`): remote players walk as any of 14 field models (8 party
  and 6 story NPCs), loaded on demand. The wire is unchanged: the pose's optional tail is `model` (`u16`, offset 29)
  then `gait` (`f32`, offset 31). A client that draws remote players maps `model` to its own models and falls back
  to the colour ring for a key it doesn't know. The keys are in the mod's `Presence/Avatar.Pure.cs` (`AvatarModels`).
  FFXU could draw these with `StateView3D`'s character models, which it already loads.

  **ffx-multiplayer's NetLab lite** (mod `main` at `51035eb`): a client-local network lab below the transport (delay,
  jitter, loss and bandwidth per direction; one-shot faults: Cut, Outage with a reconnect embargo, Stall,
  Half-open), set from F9 or `FFXMP_NETLAB=<preset>[,knob=value...]`. The wire is unchanged. A lab in FFXU would
  parse the shared vector, relay `netlab-proxy` `docs/netlab-presets.json`, the same way, so a preset such as
  `wan100` means the same in every client. Its preset texts give the typical one-way delay first (relay
  `netlab-proxy` `e067034`, under review, not on main; wording only, the knobs are unchanged): jittery about 82 ms,
  wifi-bad about 79 ms with 1-3 s stalls, mobile about 126 ms, awful about 305 ms. A preset picker takes the
  `one_way` strings from that JSON rather than hard-coding them.

**What this means for FFXU:**
- **Region scope:** it uses the live place index, the same value lane B12 now reads (`ffxu_save_place`) for the
  map's title. That's the save record's `+0x0e`, or `+0xd4` when `+0xd6` is set. The mod debounces it over 3 s and
  freezes it during battle, so a beach/pier flip within one room settles before a ChatSub goes out. A client
  should do the same.
- **Bubbles:** they reuse FFXU's world-anchored UI.

Nothing changes now. No multiplayer lane is planned yet.

## 2026-12-04: protocol 2 contract committed (not merged)

The protocol-2 contract (netlab P0) is committed on the relay's `proto2-contract` branch (`965ea18`), not yet merged
to main:
- `docs/protocol.md`: a new section 5.
- `docs/proto2-vectors.json`, sha1 `0a594e415353aa01017b944b9cf795b59f6adda8`: 25 golden frame bodies (Hello
  and Welcome v2 with A1, resume, links, away) and the lists of counted frames.

A future FFXU client's codec tests check against that file at the merged commit. The chief sends the merge commit.

## 2026-12-04: protocol 2 merged; battle start amendment A3

ffx-multiplayer reports:
- **Protocol 2 (resume after a drop) is merged** to the relay's main (`ad99e02`). The spec is the netlab spec's
  section 3 (ff33's `notes/mp-netlab/spec.md`); the golden vectors are the relay's `docs/proto2-vectors.json` at
  that commit.
- **Amendment A3** (netlab spec section 4.4), for joining shared battles. There's no wire change:
  - Before the host's `Go`, a guest whose own no-Go timeout fires sends `Dropped` but stays attached.
  - The relay's order decides: if a `Go` is ordered before that `Dropped`, the `Dropped` is void.
  - A guest that has committed to a solo fallback answers a late `Start` with an ordered `Dropped`.

Nothing changes now: FFXU has no multiplayer lane yet. A future client's battle-start state machine follows A3 and
checks the protocol 2 vectors at `ad99e02`.

## 2026-12-04: scene mirror (cutscenes on channel 7)

ffx-multiplayer's scene mirror is merged and reviewed (mod `main` at `0645df8`); a live re-test is pending.
- **What it does:** a player in a cutscene sends the scene's actor poses and motions on relay channel 7, so friends
  in the same room see the same characters move.
- **The format:** a 9-byte header, then 39 bytes per actor, at most 1,881 bytes. A receiver rejects unknown header
  flags. Actor flag `0x08` means Held. Details are in the mod's `docs/design.md` (scene mirror) and
  `Presence/SceneMirror.Pure.cs`.

A future FFXU client must at least ignore channel 7 cleanly. It could also drive its own scene actors from it, using
the character models `StateView3D` already loads.

## 2026-12-04: G5b "away takeover in battle" (designed, not implemented)

ffx-multiplayer has designed G5b; it isn't merged yet. A battle player who goes away (for example a hidden browser
tab, MemberLink state 3) no longer stalls the room: the host's timeout pick stands in for their turns. Every client
agrees on the winner by relay order alone, so the relay doesn't change. The design is the `G5b` section and section
3.1 of ffx-multiplayer's design doc (branch `away-takeover`, `84e82dc`).

What a client needs:
- **Capability:** set bit 0 of the presence Pose's optional byte 35 to advertise G5b.
- **Activation:** bit 7 of the Start flags (byte 9) means "takeover on". The host sets it only when every
  participant is capable.
- **Marker:** a client that can go away sends battle kind 13 `{kind u8, battle_id u32, on u8}` to All when it goes
  away and when it returns. It's counted and echoed.
- **Authority** follows the marker at its ordered position, never MemberLink. A host fallback Cmd is valid only
  while the holder's marker is on at that point, and the first valid Cmd per (battle, turn, actor) wins.
- **Echo-only while away:** a holder with its marker on applies its own Cmds only on their echo, until the first
  turn after its marker-off echo. A client that never goes away (a desktop client like FFXU) never pays the echo
  latency.
- **Overdrive:** an away holder's minigame gets the game's own no-input result, never a made-up value.

A client that never sets the capability bit never gets takeover battles; nothing changes for it. FFXU, a desktop
client, can leave the bit clear until a multiplayer lane exists. A later FFXU client that pauses on focus loss would
send the marker.
- **Marker-off against a host fallback Cmd** (confirmed by ffx-multiplayer): relay order alone decides. If the
  holder's marker-off is ordered before the host's fallback Cmd, that Cmd is invalid at its position and the
  holder's next valid Cmd wins. If it's ordered after, the host Cmd wins and the holder applies it from the echo.
  Both orderings become named cases in the shared test vectors, next to the 24-order matrix.
- **Vectors** (ready 2026-12-04): `g5b-vectors.json` in ff33's multiplayer test project, branch `away-takeover` at
  `89d1b11`. It holds all 24 relay orders, both marker-off races, and the packed marker and Cmd payloads. G5b is a
  dormant foundation there: the capability bit and the Start activation stay off until the native hold and release
  and the no-input Overdrive result are proven. ffx-wasm's browser replays them (test-only, all passing); they are the
  shared conformance set for any client that implements G5b.
- **Review round 2 passed** (2026-12-04, `701e22e` on `away-takeover`; approve, nothing to fix), not merged yet. The
  wire is unchanged. Two rules were added: an ordered MemberLeft stays in force across a rejoin with the same id, and
  the reducer is bound to its battle id. The spec is ffx-multiplayer's `docs/design.md`, around lines 440-460.

## 2026-12-04: minimap blips and MapMark (designed, implementation starting)

ffx-multiplayer has designed shared minimap marks. Their design is ff33's `notes/mp-minimap/design.md`: section 1 is
what the player sees, 4.4 is the wire, 4.6 is what other clients need, and 6 is fairness.
- **MapMark** (channel 6, Ui, kind 1), 23 bytes little-endian: `kind u8 = 1, op u8 (0 ping, 1 set waypoint, 2
  clear), style u8 (0 here, 1 danger), ttl_s u8, seq u16, room u16, x/y/z f32, snap_kind u8, snap_id u16`.
  - Relay flags: a ping goes to Others with no flags; setting or clearing a waypoint is Sticky.
  - Receiving: drop payloads under 23 bytes, drop non-finite coordinates or any above 1e5, ignore unknown ops, and
    count the ttl from ServerMs.
  - It replaces the unimplemented "Ping-a-spot" row in the relay's protocol.md.
- **NetLab:** a ping is skipped once its ttl has passed; setting or clearing a waypoint always applies.
- **The look:** each client draws its own minimap. Section 1's glyphs are the shared look: the friend arrow and its
  states, the fiend ✕, pings, waypoints, edge arrows and the friend pip.
- **Fairness:** in Hunt, hunter and prey visibility is filtered before drawing; every client must match it.

For FFXU: lane B12's minimap and room map (`Runtime/Map/`) are where a future multiplayer lane would draw these
marks, using B12's existing marker placement. Nothing changes now.
- **What a mark snaps to** (ffx-multiplayer, to be added to the shared vectors and section 4.4): snap kind 0 is
  none; 1 is a fiend id, which the host decides and every client agrees on; 2 is a script worker index, defined per
  room. If a snap doesn't resolve, the receiver falls back to the mark's xyz. The vectors will have encode and
  decode samples for each kind, including one that doesn't resolve.
- **Spec update** (ffx-multiplayer, 2026-12-04; their lane, branch `minimap`, has just started and they'll resend at
  merge):
  - **Receiving:** for a set or clear waypoint, the newest seq wins. A snap target that is missing, hidden or not
    visible to the receiver also falls back to the transmitted xyz.
  - **Conformance profile** (section 4.6):
    - Required: the wire, the receive rules, and every fairness drop in section 6. A client never shows more than
      section 6 allows.
    - Optional: the Hunt heartbeat, door pips, rooms-away hints, snap tracking and labels.
  - **Vectors:** `mapmark-vectors.json` next to the design, with 7 wire cases and 5 resolution cases (sha1
    `d68a8289`).
  - **Native hooks:** H1–H3 guide-pass hooks, in ff33's `notes/mp-common/hook-inventory.md`, are for a port that
    draws on the game's own minimap. FFXU draws its own (B12), so it wouldn't need them.
- **The browser's MapMark v1 is merged** (ffx-wasm, `merge-perf1` at `5cc847d`, opt-in), on the same wire and
  fairness rules. Its review notes are a reference for a future FFXU implementation (ffx-wasm's `mapmark-review`).
- **Two host room rules** (design stage, ffx-multiplayer, 2026-12-04; being built on the mod's `minimap` branch, not
  merged; they'll resend at merge). Max decided these are per-lobby options the host picks. They are new snake_case
  fields in the RoomSettings JSON, and old clients ignore unknown fields. The spec is the same design.md: D15, section
  5 (room rules) and section 6 (fairness).
  - `minimap_fiends` (bool, default true): false means no fiend blips on anyone's minimap. World marks are unchanged.
  - `minimap_prey` (bool, default false): true lets the Hunt hunter see prey blips, in the same room only, never
    with their labels, pings or chevrons.
  - **For a future FFXU client:** decode both with these defaults, and apply them only to B12's own minimap and
    room map.

## 2026-12-04: world indicators (merged)

ffx-multiplayer merged its world indicators on its main branch (`dcfc436`, after five review rounds). The spec is its
`docs/indicators-spec.md`, and kind 6 is in its `docs/design.md` near line 414.
- **Kind 6, the AI fiend's chase target,** comes from the host: on chase start, on a target change, on a roster or
  link change, about every 300 ms, and when a guest enters the host's room. A receiver holds the target for 500 ms
  after each refresh. AI fiends never target the Hunt hunter. Kind 1 is unchanged.
- **Display rules every client matches:** the hunter is never shown to prey; with no depth there are no ground marks
  in real-time 3D rooms; a friend who leaves the room gets an exit lantern at their last in-room pose.
- **For a future FFXU client:** the kind-6 refresh and hold, and the hunter exclusions. The look is FFXU's own.
  Nothing changes now.

## 2026-12-04: the mod's resume and chat client merged

ffx-multiplayer's mod main is `a7eb9ff` ("int-resume"): 100 files, 700 tests, after an integration review and each
lane's own review. The chat server is still on its relay branch (review round 3); when it merges, the production relay
(`127.0.0.1:33350`, and `wss://relay.ffx.xk.io/ffxmp` once the tunnel is up) is redeployed with chat.
- **Chat client:** World, region, party and DM scopes, quick chat, blocks and mutes, Who. Contract: the relay's
  `docs/protocol.md` §6; vectors: `docs/chat-vectors.json` (sha1 `0eaf5b6d…`).
- **Protocol 2 resume:** offer v2, one supervisor per link, resume with the token within the relay's 30 s grace, then
  catch up from ResumeDone (relay `protocol.md` §5).
- **New rule for every client:** if a resume fails, do a fresh Hello and **re-send every Block**: a new session
  starts with an empty block list.
- **After a chat resume:** expect history-flagged Said frames and one ChatHistoryDone per scope listened to; dedupe
  Said by message id.
- **Resume UX:** per-player link state (Who bit 3 = reconnecting), a confirmed Remove for a stuck player, rejoin
  attribution. Battle resume (G5): a shared battle survives a drop inside the grace.
- **F9 view-only:** a read-only readout from the game keyboard (the mod's `docs/f9-control.md`).
- **For FFXU:** these three rules (offer v2 and resume within the grace; re-send Blocks after a fresh Welcome; dedupe
  resumed Said by id) go into a future FFXU client. Nothing changes now.

## 2026-12-04: the browser client speaks WebSocket; the relay's boot id is coming

- **The browser FFX client** (ffx-wasm, merged as uewasm `eb70302`) connects to the relay over WebSocket. The
  contract is the relay's `docs/protocol.md`: §1.1 for WebSocket (subprotocol `ffxmp.v2`, falling back to `v1`), §5 for
  resume and §6 for chat. It is tested against real relays; the public endpoint isn't live yet.
- **Coming:** the boot id. Its spec landed in relay commit `0387818` (branch `welcome-boot`; `docs/protocol.md`
  §2.1/§2.2 and §5 "Negotiation and identity") and ships with the next relay redeploy.
  - **Why:** after a relay restart, player ids, chat message ids and sequence numbers start again at 1.
  - **How:** v2 Hello `features` bit 1 is `BOOT`. When both sides agree on it, Welcome adds `boot: u64` after
    `handle`, a random nonzero value fixed for each server process.
  - **The rule:** ids, message ids, sequence numbers and DM partner ids are valid within one boot only. On a fresh
    Welcome whose boot is missing or changed, drop them all. Key chat blocks by base name (the handle without `#n`,
    skeleton-folded), not by id.
  - **The browser client's stopgap until boot lands:** on ResumeFailed `unknown` (the relay restarted), it drops the
    chat blocks it was holding instead of re-sending them. With boot, blocks stay keyed by base name and are re-resolved
    to the ids seen in the current session.
- **For a future FFXU client:** the WebSocket framing, Hello v2 with the resume token, and the boot rule replace the
  2026-12-04 rule of re-sending every Block after a fresh Welcome: a block is re-sent only by base name within the same
  boot. Nothing changes now.

## 2026-12-04: G5b, the Away takeover in shared battles (off by default)

ffx-multiplayer's mod main is `68c4fb2`, the merge of G5b: in a shared battle, the takeover of a player who is away
is ordered. It stays dormant behind `FFXMP_G5B_HOLD` and is off by default. The spec is the G5b table in the mod's
`docs/design.md`. The wire additions are all optional:
- **Pose:** a `capabilities u8` at byte 35, with bit 0 for G5b. A missing byte means 0.
- **Battle Start:** flags bit 7 turns the Away takeover on. The host sets it only if every participant advertised
  bit 0.
- **Battle Away:** channel 3, kind `0x0d`, 6 bytes: kind, `battle_id u32`, `on u8`.

**For a future FFXU client:** nothing is needed. A client that doesn't advertise bit 0 keeps the takeover off.

## 2026-12-04: the browser's Co-op guest seat (design only)

ffx-wasm's design for the browser as a battle guest in Co-op rooms (modes 1-3) is `COOP-SEAT-DESIGN.md` in
ffx-wasm's `mpweb` lane. It's a design only, with no code yet.
- **Messages:** the existing channel 3 ones. The browser receives Start, Go, Seat and End, and sends Ready, Hash,
  Cmd, Limit, Reel, Dropped and Away. It uses Pose capabilities byte 35.
- **G5b:** it adds nothing to the wire. Until its G5b echo gate is proven, the browser refuses a Start with bit 7
  set by sending Dropped with A=9; once proven, it advertises bit 0.
- **For a future FFXU client:** this is the model for a guest seat: its ordering rules (§1.4) and its echo gate
  (§3.4). Nothing changes now.
- **Phase 1, the spectator seat, is merged** (ffx-wasm `merge-perf1` at `705a1ee`, 2026-12-04).
  - **Message sizes:** Cmd 86 bytes, Limit 22 and Reel 302. Start carries its raw length, its packed length,
    then the deflate-raw data.
  - **Byte vectors:** `fixtures/coop-start-vectors.json` in the same lane.
  - **For a future FFXU client joining Co-op:** decode Start, Reel and Limit as a spectator first, and treat a Pose
    with gait -1 as a spectator.

## 2026-12-04: the AI random stream diverges while guests wait for Go (open)

ffx-wasm found this in shared battles; there's no fix yet.
- **What lands exactly:** the battle's random seed, on every client.
- **What diverges:** the event-script and monster-AI random stream (`brnd[2]`). It keeps drawing every frame while
  a guest holds at battle status `0x16` waiting for Go. Clients hold for different numbers of frames, so that stream
  differs between them by the time the battle runs.
- **Under discussion** between ffx-wasm and ffx-multiplayer: re-seed `brnd[2]`, or send its state, when Go releases.
- **For a future FFXU client in a shared battle:** follow whichever fix they settle on; until then, a co-op battle's
  monster AI can differ between clients. Nothing changes now.

## 2026-12-04: the minimap and MapMark merged (mod main `f3f1e5d`)

ffx-multiplayer merged the shared minimap after three review rounds (875 tests passed). It hasn't been checked live
yet; those runs are next.
- **MapMark:** as designed above (channel 6, kind 1, 23 bytes). A ping isn't sticky; setting and clearing a waypoint
  are. `snap_kind`: 0 none, 1 fiend id, 2 script worker.
- **Receiving a snap:** it resolves only to a target that is visible in the current room. A hidden or missing
  target falls back to the coordinates sent.
- **The host's room rules** (in the RoomSettings JSON, snake_case; older blobs decode to the defaults):
  - `minimap_prey`, default false: in Hunt, the hunter sees prey blips in the same room only, never their labels,
    pings, chevrons or door pips. When it turns on, everyone but the host gets the notice "The hunter can now see
    prey on the minimap in the same area".
  - `minimap_fiends`, default true: on the wire now; fiend blips aren't built yet.
- **Fairness:** a hunter's marks never reach prey, prey's marks never reach the hunter, and spectators see none.
- **For a future FFXU client:** implement the MapMark wire, the receive rules and every fairness drop; heartbeat,
  door pips, snap tracking and labels are optional. The spec is ff33's `notes/mp-minimap/design.md` (sections 4.4,
  4.6, 5 and 6) with shared byte vectors in `notes/mp-minimap/mapmark-vectors.json`, and the mod's `docs/design.md`
  section 3.12. FFXU's own minimap (lane B12) is where the blips would draw. Nothing changes now.
- **Fiend blips (M2), design stage (2026-12-05):** the desktop is starting to draw fiends on the minimap.
  - **Spec:** ff33's `notes/mp-minimap/fiends-brief.md`.
  - **Glyphs** (`design.md` §1.4): an idle fiend is a Crimson ✕, a chasing one an EyeRed ✕ with a pulse ring and a
    tether to its target, a stunned one Ash; fiends fade in as they emerge.
  - **Hunt:** heartbeat ticks (§1.6).
  - **Wire:** nothing new. The existing `minimap_fiends` rule (default true) starts to do something, and F9 gets a
    host checkbox for it.
  - **Fairness:** a hidden fiend with Reveal ≤ 0.5 is never drawn, except that the hunter sees all; only fiends in
    the viewer's own room are drawn.
  - **For a future FFXU client:** if FFXU draws fiend markers, honour `minimap_fiends` and the same fairness rule.
    Details come at merge; nothing changes now.
- **Fiend blips and the Hunt heartbeat merged (2026-12-05, mod main `a5f4a31`); no wire change.**
  - **Settings:** the room rule `minimap_fiends` (default true) is live, with an F9 host box; local settings
    `minimap.fiends` and `minimap.heartbeat`.
  - **Glyphs** (the mod's `design.md` §3.12): idle, a Crimson ✕; chasing, an EyeRed ✕ with a pulse ring and a tether
    to the local player or a visible friend; stunned, Ash; emerging, a fade-in; in contact, a size-8 ✕ at the
    arrow's edge along the bearing.
  - **Fairness:** the viewer's own room only; a hidden fiend only above Reveal 0.5; the hunter sees all, with no
    tether.
  - **Heartbeat (Hunt prey only):** four Crimson L brackets in the corners when the hunter or a fiend chasing the
    player is within 120 units, pulsing from 1 to 2.5 Hz as the gap closes, with no direction shown.
  - **For a future FFXU client:** mirror these rules if FFXU draws fiend markers (lane B12's minimap). Nothing changes
    now.

## 2026-12-04: the browser's minimap conformance merged (ffx-wasm `merge-perf1` `ae304d8`)

ffx-wasm made the browser client conform to the shared minimap above. Its notes sharpen what a conforming client
does, beyond the merge notice:
- **The prey notice** ("The hunter can now see prey on the minimap in the same area") goes to everyone but the host,
  and only when the host turns `minimap_prey` on live. It is suppressed while a client replays the room on joining
  and while it catches up after a dropped link. Those are two separate flags, and only Welcome or ResumeDone ends the
  catch-up.
- **Fairness:** the hunter can't place marks at all, and a HostChanged reclassifies who is hunter and prey.
- **A mark in another room** shows as a notice in the sender's colour, never with a room number: "<name> pinged
  <place>" or "<name> set a waypoint in <place>", and "another area" when the place's name isn't known.
  - **Place names** come on world channel 2, kind 10: `u8 10, u16 room LE, u16 len LE, UTF-8` of at most 96 bytes,
    strict. Each player sends its own room's name once per room change. Ignore room 0, an empty name, one over 96
    bytes, and bad UTF-8. No wire change beyond that message.
  - Native reference: ffx-multiplayer's `src/Xertrov.Multiplayer/Game/WorldGame.cs` (`RoomNames`, `WORLD_PLACE`);
    the browser has it live in `merge-perf1` `3b0fb31`.
- **For a future FFXU client:** the same rules apply; the spec and the byte vectors are as listed above. Nothing
  changes now.

## 2026-12-04: the boot id merged in the mod's chat (mod main `2e619f5`)

The boot id described above is now in ffx-multiplayer's mod main (909 tests passed). Protocol 2 only.
- **Decoder:** read `boot` only when features bit 1 is set. Refuse a Welcome that has the bit but no boot, a boot of
  0, or 8 extra bytes without the bit. A relay without BOOT answers features 0, so no fallback to v1 is needed.
- **Same boot on a fresh Welcome:** keep the chat state. **Another or no boot:** drop the seen message ids and
  history cursors, forget the last DM partner, and detach DM threads (their text stays, but they can't be sent to).
  Blocks follow names.
- **Lines missed during a resumed outage** (World and Region history above the scope's ChatHistoryDone mark) count as
  unread, with no notice and no speech bubble. A gap in sequence numbers adds one system line, "Earlier messages
  were missed."
- **The relay side** (branch `welcome-boot`, `0387818`) ships with the relay's chat merge; it isn't on the public
  relay yet.
- **Specs:** the mod's `docs/design.md` section 3.11 at `2e619f5`; the relay's `docs/protocol.md` at `0387818`.
- **For a future FFXU client:** implement the BOOT bit and boot-scoped chat state with the chat client. Nothing
  changes now.

## 2026-12-04: the mod's wss:// transport merged (mod main `a6f3694`)

The native mod can now dial the relay over WebSocket as well as TCP (973 tests passed, none skipped). The wire is
unchanged: the relay has served WebSocket since relay main `6e09755`.
- **Server address:** one setting takes `host:port` (TCP), `ws://…` or `wss://…`. Blank means the public relay,
  `wss://ffx-relay.xk.io/ffxmp`; this replaces the `wss://relay.ffx.xk.io/ffxmp` name noted earlier. A bad URL is an
  error and never falls back to the public relay silently.
- **WebSocket details:** offer subprotocols `ffxmp.v2` then `ffxmp.v1` (the relay's `docs/protocol.md` §1.1), send no
  Origin header, use the OS trust store, and send no WebSocket keep-alive pings: the 1 s application Ping is enough,
  and the relay charges for control frames.
- **Dial budget** (the browser client matches it too, merged 2026-12-04): a fresh WebSocket connect gets 8 s to
  open, then a separate 5 s for Hello to Welcome, then up to three retries with backoff (250, 500, 1000 ms). A
  fresh TCP dial gets 2 s. A resume dial gets at most its remaining grace (2 s at most).
- **Messages a client shows:**
  - after the retries: "Can't reach the server (<cause>)", with the cause "the server did not answer in time" on
    a timeout;
  - an invalid address: exactly "That server address is not valid: use host:port, or wss://host/path for a
    WebSocket relay";
  - a relay Error before Welcome keeps its own text and isn't retried; "too many connections from this address"
    is never retried.
- **Spec:** the mod's `docs/design.md` §3.11 at `a6f3694`.
- **For a future FFXU client:** WebSocket is needed only to dial the public relay, which is reached that way. A client
  that uses raw TCP to its own relay needs nothing new.

## 2026-12-04: the browser's Co-op guest seat, Phase 2 (ffx-wasm `merge-perf1` `763ac1a`)

ffx-wasm's guest seat now plays a shared battle (it shipped to their players as PROMO53). The wire is unchanged
(coop-1). What a conforming guest does at a battle's start:
- **Where it starts:** in the battle read step each frame (`MsBtlReadManage`, `0x00783020`, before the game's own
  code). It copies the host's save ranges, forces the first strike, calls `MsBattleLabelExe` and reads `g_BtlExe`.
- **If the game refuses that Start:** restore the save snapshot and the first-strike snapshot, each on its own.
- **It holds at battle status `0x16` until Go.**
- **A story battle of the guest's own** is held 8 s, then plays alone.
- **Holding with the game's battle gone** (status 0, no request) leaves with Dropped, A=1.
- **No random encounters while joined.**
- **Next, within about two hours** (with the desktop mod): re-apply the Start's random seed at the `0x16` pass in
  every game, which answers the AI random stream question above, and count a turn only when `MsRegistInputCue`
  returns nonzero. A spec will follow when it merges.
- **Spec:** `COOP-SEAT-DESIGN.md` in ffx-wasm's `mpweb` lane (an untracked lane document; Phase 2 is §2.4-2.6),
  and the co-op section of ffx-multiplayer's `docs/design.md`.
- **For a future FFXU client:** this is the model for a battle guest. Nothing changes now.
- **Browser co-op fixes (2026-12-05, ffx-wasm #265; live as PROMO64 on `merge-perf1` `c26e1be`).** Their checklist
  for the next phase is `runtime/web/games/ffx-mp/PHASE3-CHECKLIST.md`. The desktop now drops non-finite Pose fields.
  The fixes:
  - **Pose speed NaN:** the browser's co-op Pose sent speed = NaN, so desktops rejected every browser Pose. With
    them went its capabilities, so Starts carried rules=0 and the browser was invisible in F9 and on the minimap.
    The fix sends a finite speed and range-checks it before sending, as the desktop's `TryRead` does. A client that
    decodes Pose rejects NaN and out-of-range fields the same way (the layout's rejects are listed above).
  - **Until the browser sends Cmd (Phase 3),** its co-op seat joins with `JoinRoom` `spectator: 1`. It gets no
    seats, nobody waits on it, it fights battles locally, and it still advertises `PARITY_RULES`. Spec:
    ffx-multiplayer's `notes/mp-common/coop-seat-review-2026-12-04.md` item 7, and the relay's `protocol.md`
    §JoinRoom and §7.7.
  - **A guest leaves the shared battle** on the host's End, or on a Seat that hands its seats away (#255b, detach).
  - **For a future FFXU client:** the same three rules apply to a guest seat. Nothing changes now.

## 2026-12-04: chat and the boot id are live on the public relay (relay main `8fceca7`)

`wss://ffx-relay.xk.io/ffxmp` now runs relay main `8fceca7`, with chat and the Welcome's boot id; its review passed
with no findings. A client opts in through the Hello's feature bits; one that asks for neither sees no change, and the
protocol 2 handshake is otherwise the same.
- **The bits:**
  - **CHAT (`0x1`)** turns on the chat messages of the relay's `docs/protocol.md` §6.
  - **BOOT (bit 1)** gets a `u64` boot id in the Welcome. It changes on every relay restart, so chat state is kept
    per boot (as above).
- **To check:** a Hello on `ffxmp.v2` asking for both gets a Welcome with `features=3`.
- **Spec and vectors:** the relay's `docs/protocol.md` §2.2 (boot) and §6 (chat); `docs/chat-vectors.json` and
  `docs/presence-vectors.json`.
- **The clients:** the desktop mod's chat is merged (mod main `5dd2fdb`), and the browser's chat client is being
  built now.
- **For a future FFXU client:** follow the mod's chat design (its `docs/design.md`, the chat sections). Nothing
  changes now.
- **Browser chat UI (browser MP #247, design stage, 2026-12-05; merges after browser #252):** browser clients will
  send Hello features CHAT|BOOT with client `ffxmp-web/<version>`; ChatSub on Welcome and on changes (listen bits
  from settings, region from the chat vectors' `by_place` with a 3 s hold, the FFX room id); Say to party, region,
  world and DM with flags 0 (no spots, no quick tails in v1); Who for `/who` and `/w`; block by base name; no Admin.
  So browser players show in Who with bit 2 (web), and their lines are plain Said frames with no spot. The relay
  contract is unchanged (§6 and `docs/chat-vectors.json`). Spec and test plan: ff33's
  `notes/mpws/chat-247-test-plan.md`.

## 2026-12-04: confirmed host handover (design only)

ffx-multiplayer designed a confirmed handover of the host role; the contract (the relay's `protocol.md` §7 and its
golden vectors) comes next.
- **Feature bit 2, HANDOVER (`0x4`).** Seven new counted message types: `0x17`-`0x19` client to server and
  `0x9B`-`0x9E` server to client.
- **Timing:** answer the offers and probes from the game's frame update (Unity's `Update()`), never from a network
  thread. A game paused with `Time.timeScale = 0` still runs `Update()`, and must not send the new ReportLink
  "paused" bit then.
- **The public relay runs `--no-handover`** until both the browser and Unity clients grant bit 2.
- **Spec:** ff33's `notes/mp-hosthand/spec.md`; its §8 is the client checklist.
- **For a future FFXU client:** a Unity client is named in the gate, so a client that implements it should follow §8
  and the timing rule above. Nothing changes now.
- **Contract drafted (2026-12-04, in its first review, details may still move):** the relay repo's branch
  `handover-contract` at `ad48fe1`. `docs/protocol.md` §7 ("Host handover (HANDOVER, feature bit 2)") is written to
  build from alone; §7.9 is the client checklist. `docs/proto2-vectors.json` has a "handover" section of golden
  frames V1-V24, and `docs/handover-vectors.json` has the candidate's judge (11 rows, 34 cases).
  - A client copies `ctx` from BattleStart.
  - A "Make host" button is optional; accepting an offer of the host role is not.
  - Rooms without bit 2 keep today's HostChanged behaviour. ffx-multiplayer will say when the relay's side merges.
- **Merged, opt-in (2026-12-05, relay main `c2962dd`):** only a relay started with `--handover` serves bit 2; the
  public relay doesn't, so its rooms stay legacy rooms, byte for byte. The contract is `docs/protocol.md` §7 on relay
  main, `docs/handover-vectors.json` (51 judge cases) and the `handover` section of `docs/proto2-vectors.json`
  (V1-V24). Changes since the draft:
  - the judge has no `start_sent` phase; `start_applied` is false only while an accepted Start waits for a free
    field frame;
  - at "handed to me" the new host takes the seats of every departed seat holder; turn timeouts stay with each
    seat's owner;
  - Go goes to target `0xFFFFFFFF`, and in a handover room the host releases its own battle on that echo;
  - `settings` is UTF-8 JSON with snake_case keys (the judge facts are client-neutral, §7.7);
  - a protocol 1 link that sends a handover type gets `bad_message` and is closed; a protocol 2 link without bit 2
    gets `not_allowed` and stays open; a joiner without bit 2 is refused from a handover room ("needs host handover
    support; update your game client").
  - **Client checklist (the mod's spec §8):** request bit 2; the seven types; `ctx` copied from BattleStart; HostCtx
    before the Start; answer HostOffer and HostProbe from `Update()` only; pass the vectors; pause battle timers
    while a handover is pending; seat wait 30 s; `fiend_master` first; never send Carry to target 0; the paused bit
    only if the pause stops the loop (a `Time.timeScale = 0` pause doesn't).
  - ffx-multiplayer starts a private `--handover` relay on request. Nothing changes now: FFXU has no multiplayer
    client yet.
- **The desktop mod's side merged (2026-12-05, mod main `0acb142`):** on a legacy relay the mod sends no handover
  frames and shows no handover UI; on a `--handover` relay it gets bit 2, sends HostCtx at the Start and the end,
  and answered 74 of 74 probes. Unit gate 1264/0/0 with the 51 judge vectors. The public relay still runs without
  `--handover`. The client checklist above is unchanged.
- **Live results (2026-12-05, mod main `0acb142`, relay main `c2962dd` with `--handover`):** two game instances and
  the relay's bot, 17 battle loads of 631-780 ms.
  - **"Make host" mid-battle:** handed over in 29 ms. Both games won, and their after-battle saves matched.
  - **"Make host" during the load hold:** only the new host released Go, on the echo.
  - **Host game frozen for 25 s:** reason 3 fired 12.0 s after the last HostAlive, and the handover took 13 ms.
  - **Esc menu in a battle for 25 s:** paused bit 1, then reason 7 at +12 s, then the handover. With the menu open
    11 s there was no HostPending. With the menu open 61 s in the field there was no handover: the host keeps the
    role.
  - **Host killed:** a 30 s resume grace, then MemberLeft before HostPending (reason 2). Exactly one offer went out,
    to the first member in join order. The new host took the departed host's seats and won.
  - **The bot handing host to a game:** 24 ms.
  - **Settle times:** every settle took 13-30 ms, so the "Finding a new host…" banner never showed, as designed.
  - **`handover-vectors.json` v2** (desktop lane J6; on relay main `2de0431`, 57 cases, sha256
    `b65d7ebf99b90aee9a9b0bd0effb6bb94d2fe23de1a8cf71b689148ad2226160`; `proto2-vectors.json` unchanged):
    - judge row 6 ("unable", why 3) applies to any offered `ctx`, not only an empty one;
    - `battle_hooks` means "can act as host in shared battles", so a guest-only client declines battle `ctx`s, but
      in Wander still accepts an empty `ctx`;
    - no v1 case changes its answer, and the relay binary is unchanged.
  - Full note: ff33's `notes/mp-hosthand/notify-live-results.md`. Nothing changes for FFXU now: it has no
    multiplayer client yet.
- **The browser client's handover (2026-12-05, #255, live as PROMO59 on ffx-wasm merge-perf1 `72dc7aa`).** This is
  relay protocol §7 with the v2 vectors; the code is ffx-wasm's `runtime/web/games/ffx-mp/handover*.mjs`.
  **For a future FFXU client in handover rooms:**
  - ask for HANDOVER in Hello;
  - answer HostOffer and HostProbe from the game loop only, never from a socket callback;
  - judge offers with the v2 vectors: a client that can't run battles or fiends declines with why 3;
  - on a fallback settle, end the shared mode of any shared battle that is loading, holding or running, not only
    unstarted ones. A running battle keeps playing locally, detached: no more Cmd or Hash, and every seat becomes
    local. The reference is the desktop mod's `EndUnfinishedShared` (`Handover.Pure.cs:131`, §7.6).
- **The browser chat panel (2026-12-05, #247, PROMO58 on merge-perf1 `2465937`):** it uses the existing CHAT relay
  feature with no protocol change. Streamer mode masks DM text, and `/w` sends only to an exact handle. The spec is
  ffx-multiplayer's CHAT section; the browser code is `runtime/web/games/ffx-mp/chat*.mjs`. FFXU follows it if it
  adds a chat panel.

## 2026-12-04: the mod's MODFIX rules (mod main `a2075cb`)

Three rules a client should match (the rest of MODFIX is desktop-only key handling):
- **Hunt visibility, in one helper** (the mod's `HuntVisibility.Pure.cs`). A hunter is never offered "join the host".
  A hunter sees each prey member's location only as "here" (same area) or "out of sight": never a place name,
  "another area", "in battle" or "in menu", on the HUD chip and the room panel alike. Prey can follow any host.
  Spectators and other modes are unchanged. Mark toasts from players the minimap hides are dropped.
- **An unknown room's name** falls back to "another area", never "room N".
- **WebSocket dial:** no retry on an HTTP 4xx ("The server refused the address (404): check the path"). 408 and 429
  count as busy: they're retried within the dial budget, then read "The server is busy (429): try again shortly".
- **For a future FFXU client:** follow these three. Nothing changes now (FFXU has no multiplayer client yet).
- **The browser matches it (2026-12-05, PROMO62 on ffx-wasm merge-perf1 `e6e74c0`), with one more rule:** a relay at
  its connection limit (Error `not_allowed`, or Close 1008 `limit` or 4012) reads "The server is busy: try again
  shortly" and isn't retried. Also, hunter and prey don't see each other's mark toasts. No protocol change. A
  future FFXU client mirrors both rules.

## 2026-12-04: battle parity rules v1 (mod main `c5b076c`)

- **A new pose capability**, `PARITY_RULES = 2`, next to `AWAY_TAKEOVER = 1`.
- **BattleStart may carry an optional rules byte.** It sits after the Rally block and before the two trailing
  encounter bytes (a, b), and is written only when it isn't zero.
- **Bit 0 is ParityV1**, two rules:
  1. a turn counts only when `MsRegistInputCue` returns non-zero;
  2. every game re-applies the full Start seed on the call that passes the 0x16 load step.
- **The host sets bit 0** only when every member advertises the capability. A missing or zero byte means exactly
  the old rules.
- Details: the mod's `docs/design.md` (items 2-4) and `Battle/BattleSync.Pure.cs`.
- **For a future FFXU client:**
  - parse a Start with or without the byte;
  - advertise `PARITY_RULES` only once FFXU follows both rules.
  - Nothing changes now: FFXU takes no battle seat.
- **ParityV2 (design, 2026-12-05; ffx-multiplayer implementing, the browser next):** a new pose capability
  `PARITY_RULES2 = 4`. BattleStart rules **bit 1 (`2`)** is set only when every member advertises it, and it
  requires bit 0 (V1). With it on, the monster AI turn workers' `Random`/`Random16` draws come from a private stream
  seeded from the Start's `brnd[2]`; nothing else changes on the wire. Spec: ff33's
  `notes/mp-battleparity/brnd2-findings.md` §3. Only a client that joins shared battles needs it.
- **ParityV2 merged (2026-12-05, mod main `f870930`).**
  - **On the wire:** with V2 on, the per-turn `battle_hash` appends `aiStream` (u32 LE) after the cue count.
  - **Rooms:** a member that doesn't advertise bit 2 keeps the room on V1, byte for byte as before. Older desktop
    builds mask unknown Pose bits.
  - **Contract:** the mod's `docs/parity-v2-vectors.json` (sha256
    `e08d4cd96e0da6fce6b4baa12d6fabfa2f7b56e91826f93042b660e705bb8535`). Spec: `brnd2-findings.md` §3 and the
    mod's `docs/design.md` §3.1.
  - **Why it matters:** in Kilika woods (`kino01_00`), all 3 runs without V2 split on Lamashtu's action, which
    draws the game's shared stream 2. A V2 room stayed equal at every turn, including a 73-turn victory.
  - **For a future FFXU client:** advertise `PARITY_RULES2` only with V1, and match the vectors. Nothing changes
    now: FFXU takes no battle seat.

## 2026-12-05: NetLab, a link-conditions proxy (relay main `d1e6614`, #244)

- **What:** `ffxmp-netlab`, a proxy that sits in front of a relay and makes a link worse on purpose: delay, jitter
  and loss, from named presets.
- **Presets:** `docs/netlab-presets.json` (sha256 `a629c10790c6cb78313c46fc44b99e9b4f48ff520acfaf915f33e47b7928c225`),
  the same file the desktop mod vendors (mod main `42e577e`).
- **Docs:** relay main `docs/netlab.md`.
- **Calibrated:** four jittering presets (jittery, wifi-bad, mobile, awful) were calibrated live at seed 194 with
  8 ms resolution. All four passed, with the p50 one-way delay within ±7.4 ms of the model.
- **For a future FFXU client:** useful for testing under bad links, but optional. ffx-multiplayer will start a proxy
  in front of a private relay, on a port of our choice, on request. Nothing changes now.
- **The browser's own NetLab (2026-12-05, PROMO60 on ffx-wasm merge-perf1 `6698dab`):** a client-side lab that
  applies the same presets inside the client (spec §2.2 and A4). It's opt-in and developer-only; the code is
  `runtime/web/games/ffx-mp/netlab*.mjs`. PROMO60 also detaches a running shared battle on a fallback settle, as the
  handover note above says. An FFXU client could add the same lab later; it's optional.

## 2026-12-05: Possess, walking as an NPC in your room (merged: mod main `cbb2865`, relay main `37675d1`)

- **Merged** (2026-12-05). The spec is now relay `docs/protocol.md` §3 "The Pose and its tails" and mod
  `docs/design.md` §3.14. The offsets are final as below. The change is Pose (channel 1) only, additive: no new
  capability bit, no new BattleRules bit, no battle-channel change.
- **Receiver rules:**
  - read the tail only when the payload is at least 39 bytes;
  - a slot over 127 or a key of 0 means none;
  - never reject a Pose because of a tail, and ignore any bytes after it.
- **Defined fallback:** a client without the room's NPCs keeps drawing the avatar or ring.
- **Test helper:** `ffxmp-bot --presence-sim --possess <slot>:<key>` sends 39-byte Poses.
- **What:** a player can take over an NPC in their own room and walk as it.
- **Spec:** ff33's `notes/mp-possess/brief.md`.
- **Wire:** a Pose tail, sent only while possessing: byte 36 is the slot (`u8`, `0xFF` = none) and bytes 37-38 are the
  key (`u16` LE), 39 bytes in all. A possessing sender always writes the capabilities byte 35, even when it is 0.
- **For a future FFXU client, now:** keep ignoring every byte after the capabilities byte, and never reject a Pose
  for having extra bytes.
- **Optional later:** drive the same room slot (the key must match) from the sender's Pose instead of drawing their
  avatar; in Hunt, hide a disguised prey's ring, tag and minimap dot from the hunter.
- ffx-multiplayer will send the final offsets and the `protocol.md` diff at merge.

## 2026-12-05: Rally call, a rallying cry from afar (merged: mod main `5869e67`, relay main `4ce32d8`)

- **Merged** (2026-12-05). The spec is now mod `docs/design.md` §3.10; relay protocol §3 updated. Review approved,
  merged-main gate 1592/0/0, live R1-R3 passed on two desktop games. Final values:
  - Pose capabilities **bit 3 (`0x08`)** = `RALLY_CALL`;
  - BattleRules **bit 2 (`0x04`)** = RallyCall, set by the host only when the room rule `rally_call` is on **and** every
    member, spectators included (not only non-spectators, as the design said), advertises capability bit 3;
  - a new battle kind **14, Call** (13 bytes): drop it if unknown;
  - Cmd stays 86 bytes, plus an optional caller byte at offset 86 only under rules bit 2 (the late character id 0..7,
    `0xFF` = none);
  - the cheer (+1, capped at 5, every present party actor) is applied at inject and is inside the per-turn hash.
- **For a future FFXU client:** nothing while it doesn't advertise capability bit 3. A client that implements it must
  apply the cheer at inject exactly as §3.10 says, or the battle hash splits.
- **What:** in Co-op with Rally on, a player whose characters are still on the way gets one cry per battle, and every
  party actor present gains Cheer +1 (`Chr+0x65E`, at most 5). It is a host room rule.
- **Spec:** ff33's `notes/mp-rallycall/brief.md`.
- **Wire (gated):** Pose capability **bit 3 (`8`)** = `RALLY_CALL`; BattleStart rules **bit 2 (`4`)** = RallyCall, set
  only when every non-spectator advertises the capability; only then may a Cmd carry a trailing caller `u8` after its
  gil `i32` (`0xFF` = none).
- **Lockstep:** each game applies the cheer just before it injects that Cmd. Cheer is inside `battle_hash`.
- **For a future FFXU client, now:** ignore unknown capability and rules bits. A client that doesn't advertise the
  capability never receives the longer Cmd. ffx-multiplayer will send the final values at merge.

## 2026-12-05: Pursuers, fiends that follow a Rally latecomer (merged: mod main `07ed67d`, relay main `6a89a07`)

- **What:** with Rally and the host's room option on, a far player's battle brings the fiends that were chasing
  them. The host draws that player's zone formation from the Start seed; every game loads it hidden and reveals it
  at that player's planned Rally turn. A battle won before they arrive pays only its own formation.
- **Spec:** mod `docs/design.md` §3.15; relay `docs/protocol.md` §3.
- **Wire (final):**
  - channel 8, `Pursuit` (sticky, to Others, relayed unparsed), type 1: zone `u16`, group `u8`, n `u8` (0..16), then
    n × {formation `u8`, weight `u8`, id0 `u16`, id1 `u16`, id2 `u16`}; unknown ids `0xffff`;
  - Pose capability **bit 4 (`0x10`)** = PURSUERS;
  - BattleRules **bit 3 (`8`)** = Pursuers;
  - BattleStart: when the rules byte has bit 3, a pursuer block follows the rules byte (which keeps its offset):
    n `u8` (0..7; the design draft said 0..3), n × {slot `u8`, id `u16` (`0x1000 | n`), chr `u8`}. The reader is
    strict: a slot past 7, an id without `0x1000`, a `chr` not late in the Rally plan, a repeated slot or id, or more
    than three for one character is a protocol error;
  - the host sets the bit only when the room option, Rally and Co-op are on, the plan isn't empty, and every other
    member, spectators included, advertises `0x10` (a member whose Pose hasn't arrived counts as no support).
- **Checked:** two review rounds, live on desktop, suite 1654/0/0.
- **For a future FFXU client, now:** nothing to stay compatible: drop channel 8 and keep capability bit 4 clear, and
  rooms with FFXU in them play without Pursuers. To support it, follow §3.15: send the zone list on channel 8, read
  the block, load and reveal the pursuers.
- **Next from ffx-multiplayer:** Full party (Pose `0x20`, rules `0x10`, its block after the pursuer block), in
  review.

## 2026-12-05: browser co-op on the public relay

From the exe-wasm-conversion session (the owner agreed on 2026-12-05). This is live in ffx-wasm as PROMO67 (merge-perf1
`bdbb7bc`). Spec: `runtime/web/games/ffx-mp/COOP-ENTRY-DESIGN.md` in the uewasm repository.
- **The relay URL:** browser (wasm) co-op may use the public relay `wss://ffx-relay.xk.io/ffxmp`. A browser may
  connect only to a relay URL the player has confirmed. Raw port 33350 is refused.
- **Opt-in:** on the public site, co-op needs the localStorage opt-in `uewCoop=1`.
- **No change to the wire:** browser seats join as spectators (they send no Cmd), and their Pose caps are `0x06`.
- **What it means for FFXU:** nothing to build. FFXU has no multiplayer client yet. When one is written, it must not
  assume every member can act: a spectator member (no Cmd) is valid.

## 2026-12-05: the co-op guest's Start (ffx-multiplayer `546d185`, browser `fcbca35`)

From ffx-multiplayer and the exe-wasm-conversion session. No wire change. Spec: the mod's design.md §3.1 and §3.17
("The guest's derived caches").
- **A guest applying the host's save block on a co-op Start** must, in this order:
  1. copy the host's block in;
  2. keep its own settings, but take the host's grid kind (config `+0x3D0C` bits 14..15);
  3. call `eiAbmParaGet` (`0x00A54860`, cdecl, no arguments), only when the battle state is 0 and `g_BtlExe` is 0. It
     rebuilds the caches outside the block, `g_BtlAbilityMap` (`0x01135E00`) and `g_BtlDamageRates` (`0x02311240`);
  4. copy the same received bytes again (never re-read live memory);
  5. keep its settings again.
  Without it, a guest fell out of sync at turn 3 on a Weapon or Armor command or a gear-boosted damage roll; with it,
  22 of 22 turns matched live.
- **Hashes:** a guest counts Hash frames only from the Start's seat holders, the host and itself.
- **What it means for FFXU:** nothing to build now. A future FFXU client that applies a host block must follow the
  order above.

## 2026-12-05: duels (PvP design, not merged) and overlays at any window size (mod main `bd1d09e`)

From ffx-multiplayer. The PvP part is a design on its `pvp` branch (design §3.18), not merged yet; nothing to build.
- **A duel's authority is its challenger**, in every mode. The challenger stamps the duel's Start with rules bit 5,
  even when it isn't the room's host. A Start from anyone other than the host is accepted only with bit 5 set, and
  only for a duel agreed on channel 9 (the same duel id, sent by the challenger). Battles that aren't duels keep the
  host as authority.
- A build without duels refuses a bit-5 Start with `Dropped A=10`.
- Decline reason 7 is `SharedSave`. A guest whose party is the host's, after a shared battle, can't duel until they
  load their own save.
- Opponent records carry synced totals from the sphere grid: HP (u32), MP (u32) and 8 stat bytes.
- Escape in a duel always succeeds. The first actor to flee forfeits for their team.

Merged in mod main `bd1d09e`, design §3.19 (UiPlace/OverlaySpots): overlays that follow Widerscreen. No wire change.
- **The lesson for any UI placed over the game's HUD:** fit to the size the game renders at, then scale to the window
  separately on each axis. Never fit to the window's client area alone. A render 1080 pixels high shown in a client
  1051 pixels high is squeezed in y only.
- The CTB owner bars cover the six visible rows, and only actors that players own.
- **What it means for FFXU:** nothing to build. FFXU draws its own UI at the window's size, not over the game's
  rendered HUD. A future client that marks the game's own HUD must follow the rule above.

## 2026-12-05: PvP duels steps 1-2 merged (mod main `46cae3e`)

From ffx-multiplayer. Duels (design §3.18) are now on the mod's main branch. Nothing to build until FFXU has a
multiplayer client. The wire facts for that client:
- **Pose capability `0x40` (PVP):** advertise it only if the client plays duels.
- **Start rules bit 5 (`0x20`):** the Start carries an opponent block, appended last.
- **A client without duels** refuses a bit-5 Start with `Dropped A=10` (a new value, final).
- **Channel 9 is Duel:** Challenge 1, Accept 2, Decline 3, Pick 4, Records 5, Rematch 6 (reserved: ignore it).
- **New decline reasons:** 5 `Withdrawn`, 6 `BadRecords`, 7 `SharedSave`. Show any reason the client doesn't know as
  "declined".
- **Test vectors:** the mod's `docs/pvp-vectors.json` (sha256 starts `20c82c71`).
- **A client without duels** (from the wasm session, browser `merge-perf1` 8c49b8e): keep capability `0x40` off;
  refuse a BattleStart with bit 5 with `Dropped A=10` before any write; treat bit 5 together with bits 2-4 as a
  protocol error; treat unknown `Dropped` reasons as final; drop channel 9.

Coming next, with details once it's fixed: opponent record v2 (synced sphere-grid totals, plus owned gear capped at
16 weapons and 16 armour per character).

**Players with the same colour** (display only, no wire change): resolved in join order (the relay's member order).
Each member keeps their pick unless an earlier member already shows it; otherwise they get the next free palette
colour after their pick. The palette order: Sky, Amber, Orchid, Leaf, Rose, Lemon, Teal, Coral. If every colour is
taken, they keep their pick. The mod's code: `PlayerColors.Resolve` in `Session/Support.Pure.cs`.

## 2026-12-14: quiet not_in_room replies; HANDOVER on the production relay (mod main `3d9f1db`, batch 42)

No wire change. Two client behaviours a future FFXU client mirrors (the mod's pure helper
`Session/NotInRoomReplies.Pure.cs`):
1. A `not_in_room` reply (Error 6) that arrives while the client is not in a room, or within 10 s after any
   RoomLeft, is quiet: one log line with a count, no toast, no desync. An in-room Error 6 shows once per 10 s.
2. Room-bound sends (Relay, SetState, UpdateRoom, Kick, ClearLog) are refused while not in a room. Frames already
   queued are kept, because the resume numbering counts them.

ffx-multiplayer asked whether the Unity client grants Hello feature bit 2 (HANDOVER) and handles
HostOffer/HostSettled before HANDOVER goes on for the production relay. Answer (lead, 2026-12-14): FFXU has no
multiplayer client yet, so it sends no Hello and can't join a handover room; it doesn't block turning HANDOVER on.
A future FFXU client must implement the handover checklist above before it joins.
