# B379 mod-toast-fit: a mod's own toast text runs past the feed's row

Follow-up (a) from the B370 primer-nits review (BACKLOG, 6e8550f63). B370 made the host cut its own refusal
toasts to the pickup feed's width with an ellipsis, reason first (`ModHost.Api12.cs`: `ToastWidth`, the width
table pinned to the feed's font by a test). A mod's own `ffxu.ui.toast(text)` is not cut by the host: grant-ap's
"not in battle (the results pay AP there)" is about 575 px by the host's estimate on a 380 px row, so the feed's
own clip cuts it mid-word.

## Do

1. A test that fails first: a long `ffxu.ui.toast` text from a mod is shown at most one row wide, cut at a word's
   end with "…", using the same width measure as B370's host toasts.
2. Apply the same cut to every toast a mod can raise (find them: `ffxu.ui.toast` and any other Lua path into the
   pickup feed), keeping the mod's name rule B370 uses. Don't change what the text says.
3. Check the bundled mods' toast texts (`StreamingAssets/mods/*/main.lua`) with the measure and list any that
   are cut; shorten a bundled mod's text only where it reads badly when cut.
4. `docs/modding.md`: one line saying toasts are cut to one row.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Modding|Toast|Pickup|Cheat|Primer"`.
- No player run needed unless you change the feed itself.

## Not this lane

- The feed's look; new Lua API.
