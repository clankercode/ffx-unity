-- FFXU's own mod: multiplayer (docs/modding.md, API 56). Off by default; it opens no link by itself: only the player's
-- own press in its window does, and only while Settings › Mods › "Allow network mods" is on.
local allowed, why = ffxu.net.allowed()
ffxu.log(allowed and "ready: a relay may be reached" or "no network: " .. why)
