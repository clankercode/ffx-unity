# Lane B28 `battle-polish`: monster portraits that fill their circle, then the Overdrive screens

Read `docs/lanes/RULES.md` first; its rules apply here.

## Why

The owner, 2026-12-04:
- "Monsters' CTB pictures are too zoomed out": Geosgaeno small in its circle, hard to see (picture in the main
  tree's `.scratch/owner-2026-12-04/ctb-monster-zoomed-out.png`).
- "implement overdrive interfaces": each character's own Overdrive screen, drawn by FFXU in both looks.

Both are in `docs/lanes/BACKLOG.md` under "Battle UI".

## Part 1: monster portraits (small; land it first)

- **Today:** a person is framed from their head bones (`FindHead`,
  `Runtime/UI/Battle/BattlePortraits.cs:251`). A monster is framed from its whole renderers' bounds, so a big or
  long monster shrinks to fit, and any wide part (tails, effect meshes) makes it smaller still.
- **Do:** frame a monster on its head or upper body. Use a head bone if the skeleton names one; otherwise use the
  upper part of the posed bones' box, toward the end the monster faces. Fill the circle and keep the face in it.
- **Check a range of shapes:** Geosgaeno, a Sinspawn, a flan, a bird, a wolf, and an aeon (Valefor). Make a contact
  sheet of the portraits before and after, in both looks, and look at it.
- **People must not change:** compare their portraits before and after, pixel for pixel or within the usual tolerance.

## Part 2: the Overdrive screens (research first, then one character at a time)

- **What exists:** the battle menus (lane B21, `Runtime/UI/Battle/`) draw the Overdrive command and the gauge.
  ffx-rust's battle docs (`upstream/ffx-rust/docs/formats/battle.md`) list `limit_charge` (`+0x5bc`),
  `limit_charge_max` (`+0x5bd`) and `limit_mode_selected` (`+0x5bb`) on the battle character. Nothing documents an
  Overdrive screen's own state yet.
- **Research first.** Find, for Tidus's Swordplay, the game's state while the screen is up: the timing bar's
  position and speed, the hit window, the time left, and the result. Look in ffx-rust's docs, the snapshot, and
  ff33's notes. Write what you found to `docs/formats/overdrive.md`, with addresses and how you checked them. If
  it needs new snapshot fields, add them in native code with a native test.
- **Then build Swordplay:** FFXU draws the screen in both looks, reads the player's input at the game's own timing,
  and the game applies the result. A self-check drives it on a developer save where Tidus's gauge is full (or set
  the gauge in a test save the lane makes; never touch the owner's saves).
- **Then, one at a time:** Wakka's Slots, Lulu's Fury, Auron's Bushido, Kimahri's Ronso Rage, Yuna's Grand Summon,
  Rikku's Mix. Report each one as it goes green; the lead lands them one by one.

## Checks

- EditMode tests for the framing and for each screen's logic.
- x-left runs with clips at 60 fps, real speed: the portraits (part 1) and each Overdrive screen in use.
- A 3-save sweep (7, 15, 27) shows that the field and the battle look the same where this lane didn't mean to
  change anything.
- Cost on the exclusive lock (at most 300 s), once per part: at most 0.2 ms per frame for a screen.

## Files you own

`Runtime/UI/Battle/BattlePortraits.cs`; new files under `Runtime/UI/Battle/Overdrive/`; the Overdrive hooks in the
battle menus; `docs/formats/overdrive.md`; and tests.
