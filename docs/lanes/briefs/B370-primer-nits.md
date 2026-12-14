# B370 primer-nits: B365's two small follow-ups

Follow-ups (a) and (b) from the B365 primer-scan review (`.scratch/landed/primer-scan/REVIEW.md` in the main tree,
lines 70-110). Small, easy work; no new feature.

## Do

1. **(a) Refusal toast.** With Allow cheat mods off, pressing "Learn all primers from my saves" shows a toast that is
   cut to "Primer Helper: learn 25 primers from …", so the reason ("cheat mods are off") never shows. It also says 25
   (the union of every save's primers) while the button says 18 (the ones still missing). Make the toast short and
   lead with the reason (for example "Primer Helper: turn on Allow cheat mods to learn primers"), and make any count
   it shows the same number the button shows. Check the other Primer Helper toasts and the Esc › Mods buttons for
   the same two faults. The mod is Lua (`primer-helper`); fix it there if the text lives there.
2. **(b) One no-game map list.** `native/ffx-unity-core/src/cheats.rs` copies the list of maps that mean "no game
   loaded" (0, 23, 0x15c, 0x15d) five times. Make it one helper and use it everywhere; check other native files for
   the same list and use the helper there too if they are cheat or reader gates. No behaviour change.
3. Tests: one that fails before (a) (the toast text starts with the reason and fits; the count matches the button),
   and keep `0b1b5b69c`'s class test green for (b).

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Modding|Cheat|Primer"`.
- No player run needed unless the toast can only be checked live; then one x-boss run with a developer save.

## Not this lane

- (c) the developer-save timing test; the scan or grant logic.
