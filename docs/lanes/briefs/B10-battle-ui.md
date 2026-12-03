# Lane B10 `battle-ui`: the CTB bar, enemy names and the battle results, redesigned

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- `docs/superpowers/specs/2026-12-03-ffx-unity-design.md` (sections 2a, 8, 12);
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/` (`BattleHudView`, `BattleMenuView`, `BattleEndView`, `Ui`, `MenuList`,
  `ffxu.uss`);
- the snapshot types `Battler`, `BattleEnd`, `BattleEndRow`, `BattleTarget` in `Api/GameStateApi.g.cs`;
- ffx-rust's `docs/formats/battle.md` (the CTB fields: `MsGetCTBlist`, `current_ctb`, `default_turn_delay`,
  `MsCalcDamageCTB`; the results screen), `monster.md` (`MsBtlReadMonster` copies the monster's name into the
  actor) and `kernel.md`.

Write in English.

## Why

The owner, 2026-12-03, on the CTB (turn order) bar:

> "we refer to enemies like `[m070]` which isn't very useful, so we need to get their names, but also we should
> show the same information in our CTB bar (including the tick/delay stuff as indicated by the purple boxes and
> horiz position of avatars in base game). You are free to redesign the CTB bar however you like, but it should be
> vertical still, and should show little icons/avatars/things for enemies and characters. One way ... a little
> camera focused on that enemy ... If the 'avatar' is of a live animation, we could have the focused avatar(s) get
> bigger ... the current battle actor and optionally the fiend/enemy they're targeting."

On the results screen:

> "show more details (all the details that the game shows) but also we should keep a persistent "+XYZ" for the AP
> earned on screen ... count-down/up (for both AP and gil) ... a progress bar over the text, like as a mask ... you
> can go with a better option too (in fact, I want you to always improve my decisions if you can)."

## Scope

1. **Names.**
   - Monster names in the player's language, everywhere a battler is named: the CTB, targets, the HUD and results.
   - The battle actor holds the name `MsBtlReadMonster` copied in. Read it with a native call in your own ABI file
     (for example `ffxu_battler_name(g, index, buf, cap)`), and decode it with the game's charset (`ffxu_decode_text`).
   - The snapshot schema belongs to ffx-rust (upstream, read-only), so don't change it.
   - Same-named monsters get letters as the game does (A, B, C), if it does. Check this.
2. **The CTB bar (vertical, right side; redesigned).**
   - **Show at least what the game's CTB window shows.** Read the game's own CTB window code and data first: the
     list from `MsGetCTBlist`, the order and the ticks, the preview while choosing a command (where the actor will
     land after this action), the purple boxes and the horizontal shifts (find what they mean: delay, haste and
     slow, the counter, the target's preview), and who is acting.
   - **Avatars for every entry.** Party members and fiends, live where it matters:
     - The current actor's avatar, and the target's while one is being chosen, are larger and live-animated.
     - The others may be cached stills, refreshed now and then. Monsters of one kind share one.
     - Ways to do it: a portrait camera rendering the battler (layer-isolated, or by drawing just its renderers with
       a command buffer) into an atlas of render textures. Choose the cleanest. Budget: under 0.5 ms of GPU and
       0.2 ms of CPU for the whole bar at 1080p, with no allocation per frame.
   - **Motion.** Entries animate to their new places as the order changes (at most 200 ms), never blocking input.
   - **Turn ticks.** If you can show the time to each turn (ticks) in a way that is clear, do. That's an
     improvement over the game's window. Hidden values that the player can't see in the game (such as an enemy's
     exact HP) stay hidden unless the game shows them (Scan or Sensor).
3. **The results screen (redesigned).**
   - Show everything the game's results screen shows:
     - gil won;
     - AP per character, with the overkill bonus marked;
     - items obtained;
     - equipment obtained, with the "inventory full" state;
     - sphere levels gained;
     - anything else the snapshot's `BattleEnd` carries (`GilStep`, `Side`).
   - Keep the persistent "+N AP" per character and "+N gil".
   - For the count, consider the owner's idea (a progress fill masking the text) and improve on it where you can.
     For example, each character's AP bar fills toward the next sphere level. When it crosses a level, an S.Lv pip
     pops, and the "+N AP" stays beside it. The gil total counts up with a fill sweeping across the number. The
     count follows the game's own count (`GilLeft`, `GilStep`), so skipping (Confirm) jumps to the end as in the
     game.
   - Mouse, touch and pad on everything.
4. **Wide and narrow screens.** Lane B11 (`viewport`) adds a UI safe area for ultrawide and narrow aspects. Lay out
   the bar and the results relative to that container. Until it lands, use the panel's own root. Avoid hard-coded
   screen positions that would break at 21:9 or 4:3.

## Checks

- **EditMode tests:** name decoding, the CTB model (order, ticks, preview) from recorded snapshots, the results
  model.
- **Native tests** for the name call.
- **Player runs** (`--language=en`), with pictures in `.scratch/b10/`:
  - `--selftest-battle --devsave=7` or the battle request (formation 3,0,0): pictures of the bar in turn order, the
    preview while choosing, a target being chosen, and the results screen during the count and after it;
  - a battle with several monsters of one kind, for the naming.
- **Visual review:** use the `visual-review-and-fix` skill until both of its reviews pass.
- **GPU cost** on the real GPU, through the isolation skill's Agent desktop.
- Linux and Windows builds, the privacy check passes, nothing of the game in git.

## Files

You own `BattleHudView.cs`, `BattleMenuView.cs` and `BattleEndView.cs` (lane B4 has finished), the new portrait
code under `Runtime/UI/Battle/`, your native ABI file and its header block. Report problems in other lanes' files
instead of fixing them there.

Commit in your worktree, `lane(battle-ui): ...`. When a slice is green, ask the lead to land it. Report at most 400
words.
