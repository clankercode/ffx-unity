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

- **The relay's WebSocket transport is designed, not built:** `notes/mp-ws/design.md` in ff33's notes. It's for
  the browser client. Desktop and native clients keep raw TCP on port 33333, unchanged.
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
