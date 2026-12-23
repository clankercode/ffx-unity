# Multiplayer

FFXU's multiplayer mod. It is off by default in every build.

## Turning it on

1. Settings › Mods: turn "Multiplayer" on.
2. Settings › Mods: turn "Allow network mods" on. Without it the mod runs but opens no link.
3. Give a relay address. There is none built in; `--net-relay=URL` names one for a single run
   (`tcp://host:port`, `ws://host:port/ffxmp` or `wss://host/ffxmp`).

A mod never sees or names the address, and an automated run reaches only a relay on this machine.
