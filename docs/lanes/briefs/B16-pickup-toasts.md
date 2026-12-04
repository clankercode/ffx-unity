# Lane B16 `pickup-toasts`: what a chest gives shows as a toast, and the player keeps control

Read `docs/lanes/RULES.md` first; its rules apply here.

## Why

The owner, 2026-12-04:
> "when opening a chest, often it says the item and then makes you wait then you can press confirm. It's so slow.
> Can we have more like a toast/notification type feed that says what you get from chests? Then we don't have to
> block player inputs, just return control immediately."

## What exists

- **The game's own flow.** Opening a chest runs the chest's script: it gives the treasure (`msFieldItemGet`,
  `0x00799420`: kind 0 gil = amount × 100, 2 item, 5 equipment from `buki_get`, 10 key item; ffx-rust
  `docs/formats/kernel.md` "Treasure") and opens an ordinary message window, "Obtained X!", that waits for confirm.
  The player gets control back only once the window closes.
- **How to recognise that window** (ff33 research `research/ffx/2026-11-22-dialog-text-capture.md` §10, verified):
  field "obtained" windows are normal message windows whose text contains `{VAR:n}` with a variable of kind `0x37`
  (the field pickup record: kind, id, count) or `0x33` (an item name). Lane B13 (text-vars) already expands these
  variables, in `native/ffx-unity-core/src/abi/message_text.rs` and `MessageView`.
- **Inventory changes** can be read directly (ff33 `mod/control/InvWatch.Pure.cs`: item counts, eight key-item
  words, 200 equipment records of 22 bytes, gil). Their notes: two identical samples make a change stable, and a
  load, the title or a menu re-baselines.
- **FFXU's message view** draws the game's windows (`Runtime/UI/MessageView.cs`); the confirm is the game's.

## Design

1. **Recognise a pickup window, precisely.** A message window in the field whose text holds a pickup variable
   (kind `0x37`, or `0x33` in an "obtained" line), opened while the treasure was just given. Use the game's own
   data for what was given (the pickup record, or the treasure the script just handed out), not the window's text.
   Never match on English words. Story messages, choices, shops, and windows with more than the pickup line are
   never touched.
2. **Don't block.** When a pickup window opens:
   - close it the way the confirm would, at once: the game's own window-close path at a frame boundary
     (`enqueue_boundary_job`), so the script continues exactly as it does after a press. Prefer that to faking a
     key press.
   - don't draw the window at all (not even for one frame);
   - the player has control back as soon as the script returns it, with no wait.
   Check what the confirm does besides closing (a sound, a flag, the script's next step) and keep it.
3. **The toast feed.** FFXU's own UI, bottom left above the minimap's reach (or where the B11 safe area puts it):
   - one row per pickup: a small icon by kind (gil, item, equipment, key item), the name from the game's text in the
     game's language, and the count ("Potion ×2", "1,000 gil");
   - rows stack, newest at the bottom, up to four; each stays about 3 s, then fades; identical pickups within a
     second merge ("Potion ×4");
   - key items stay a little longer and stand out;
   - no allocation per frame, nothing drawn when the feed is empty;
   - the game's own pickup sound still plays.
4. **Where it applies.** Chests and other field pickups that open this single "Obtained" window. Not battle
   rewards (the battle results screen is lane B10's), not story rewards whose window says more than the pickup
   (keep those as the game shows them), not shops.
5. **A setting.** B7's Gameplay page: "Item pickups: Toast / Classic message", default Toast. Classic keeps the
   game's window and wait unchanged. `--look=classic` and the sweep keep the game's own behaviour unless a check
   asks for the toast.
6. **Also for messages from the game's other pickups** (an item left on the ground, a reward from an NPC that
   only says "Received X!"), if the same window kind is used. Report which ones the rule covers.

## Checks

- **Native tests:** the pickup-window rule on the windows of at least three chests (gil, an item, a piece of
  equipment) and one key item; a story message with a variable that is not a pickup is not matched.
- **Player runs** (`--language=en`, `--assume-focus`, a fresh `--data-dir`; on x-alpha or x-left through
  `tools/xleft.sh`, never on this machine, as RULES.md says):
  from a developer save next to a chest (Besaid has several; pick one and say which), open it:
  - the toast appears with the right name and count;
  - the inventory gains exactly what the classic flow gives (compare with a run on the Classic setting: the same
    items, gil and flags afterwards);
  - the player has control within two frames of the window's opening (log the frame numbers);
  - the chest is marked opened (its flag), and opening it again gives nothing.
  - Run it again in German (`--language=de`): the name comes from the game's text.
- **Pictures** in `.scratch/b16/`: a toast with one row and with three, over the field. Then the visual-review-and-fix
  skill until both reviews pass.
- **Real GPU:** one run on x-left (`tools/xleft.sh`) to check the feed costs nothing measurable.
- Linux build, EditMode tests, the privacy check.

## Files

- **You own:** a native ABI file for the pickup rule and the close (`abi/pickups.rs`, its header block), a new
  `Runtime/UI/PickupFeed.cs`, and their tests.
- **Small, named changes allowed in:** `MessageView.cs` (skip drawing a window the rule claims), `UserSettings.cs`
  and B7's Gameplay page (the setting, after B7 lands), `abi/message_text.rs` (reading the pickup variable).
- `enqueue_boundary_job` is the PC-menu lane's seam; use it, and don't change its contract.

## Slice 2: the backlog's `MessageView` items

After the toasts land, take the three backlog entries that wait for the next lane touching `MessageView` (full
text in `docs/lanes/BACKLOG.md`; move each into this brief when you start it and delete it there):
1. **Opening quotes point the wrong way** (Auron's "We called it "Sin.""): open and close by context, or a straight
   quote, with a test.
2. **Log unsupported game-text pen arguments once each**, with the reviewer's draft tests in
   `.scratch/followups/text-vars-pen-args-and-alloc-tests.patch` (in the main tree).
3. **The UX self-check stops at the choice** (`--selftest-ux` phase 4 on map 46): find which landed change broke it,
   fix it, and keep the self-check green.

Commit in your worktree, `lane(pickup-toasts): ...`. When a slice is green, ask the lead to land it. Report at most
400 words.
