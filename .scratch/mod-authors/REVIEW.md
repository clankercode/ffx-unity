land with follow-ups (head b3035adfd)

# Review B487 mod-authors (Sonnet, medium)

## Findings and fixes
- Merge: `git merge ffxu-dev` was clean. `CurrentApi` stays 40: ffxu-dev is at 37, walk-model-mod uses 38, B484 uses 39,
  no brief claims 40. Nothing assumes consecutive numbers (API table is per-version; tests only pin the current value).
- Parsers: OK. `Parse` is strict (wrong types, plain-string `authors` -> error naming `authors = ["A", "B"]` and
  `author = "A"`); `ParseFileMod` is lenient (`ReadAuthors(strict:false)`, never throws). Trim, drop empties, dedupe,
  cap 8 names / 60 chars, both keys merge.
- Card by-line: `enableRichText = false`, hidden with no author, `flex-shrink: 1; min-width: 0; overflow: hidden;
  text-overflow: ellipsis`. **Finding:** in the lane's pictures the long name is cut mid-word ("...going and gol" /
  "goi") with no "...". It was the parser's 60-char cap clipping the name, not an ellipsis (the name was 60 chars, so
  the label never overflowed). **Fixed (b3035adfd):** a name over the cap is now cut to 59 chars and ends "…"; docs say
  so; test checks the cut name ends "…" and that exactly 60 chars is kept whole. The USS ellipsis stays for a narrow card.
- `ModActionsView` (Esc > Mods): shows only the group name (no version), so no by-line is needed there.
- Lua `ffxu.authors`: read-only via `ReadOnly(...)`, only at `Api >= 40`; test checks write fails, nil at api 39.
- Docs and bundled mods: key table, `ffxu.authors` row, "API version 40" section; all 16 bundled mods have
  `author = "FFXU"`; no person's name added.
- Tests: 7 in `ModdingApi40Tests.cs`; not reverted-and-rerun (the CurrentApi test failed first in the lane's own log).

## Checks
- `tools/unity.sh check`: compile ok (after the fix).
- Filtered EditMode (the brief's filter): 322 total, 322 passed, 0 failed (result XML .scratch/unity-EditMode.yLaZhJCu.xml).
- Privacy check clean.

## Pictures
The lane's pictures were not retaken: the fix changes only text content (parser cut), not drawing.
`.scratch/mod-authors/pictures/settings-p6-1920x1080.png`, `...-900x700.png` are from before the fix (long name shows no "…").

## Follow-ups
- The card's own CSS ellipsis (very narrow card, several short names) was not seen in a picture; retake at
  900x700 with a long list of short names if wanted.
- Not checked at UI 75 %.

## Owner check
Settings > Mods, with a test mod folder whose `mod.toml` has `author = "XertroV"`: its card shows "by XertroV" after the
version, small and muted. Try `authors = ["Alice", "Bob"]` ("by Alice, Bob"), no author (nothing), and a 100-character
name (cut and ending "…"). The on/off checkbox must stay on the card. Bundled mods show "by FFXU".
