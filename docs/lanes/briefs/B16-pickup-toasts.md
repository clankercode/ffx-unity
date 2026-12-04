# Lane B16 `pickup-toasts`: what a chest gives shows as a toast, and the player keeps control

Read `docs/lanes/RULES.md` first; its rules apply here.

## Why

The owner, 2026-12-04:
> "when opening a chest, often it says the item and then makes you wait then you can press confirm. It's so slow.
> Can we have more like a toast/notification type feed that says what you get from chests? Then we don't have to
> block player inputs, just return control immediately."

## What exists

- **The game's own flow** (corrected in slice 1; see "What slice 1 found and built"). Opening a chest runs the
  chest's talk entry, which calls the field reward native `0x015b` (`0x0085a8a0`) with the treasure's number. In one
  update that native gives the treasure (`MsFieldItemGet`, `0x00798fd0`: kind 0 gil = amount × 100, 2 item,
  5 equipment, 10 key item; ffx-rust `docs/formats/kernel.md` "Treasure"), picks the "Obtained X!" text
  (`TkBtlEndGetText`) and opens an ordinary message window that waits for confirm. Its poll returns once the window
  closes (then, for equipment that did not fit, the discard menu). The player gets control back only after that and
  the script's last steps.
- **How to recognise that window:** by the call that opened it, not by its text. The first assumption (ff33 research
  `research/ffx/2026-11-22-dialog-text-capture.md` §10: a `{VAR:n}` of kind `0x37` or `0x33` in the text) does not hold
  for chests: no event script's chest uses those variables, and the reward texts' variables are kinds 0 and 1.
- **Inventory changes** can be read directly (ff33 `mod/control/InvWatch.Pure.cs`: item counts, eight key-item
  words, 200 equipment records of 22 bytes, gil). Their notes: two identical samples make a change stable, and a
  load, the title or a menu re-baselines.
- **FFXU's message view** draws the game's windows (`Runtime/UI/MessageView.cs`); the confirm is the game's.

## Design

1. **Recognise a pickup window, precisely.** The window the reward native `0x015b` opens: a bank 0 window opened in
   the same update (and by the same call) that gave the treasure and picked one of its reward texts. What was given
   comes from the spoils record the native fills, not from the window's text. Never match on text or English words.
   Story messages, choices, shops, the ability teacher (`0x0216`) and windows a script opens itself are never
   touched.
2. **Don't block.** When a pickup window opens:
   - close it the way the confirm would, at once: the game's own window-close path at a frame boundary
     (`enqueue_boundary_job`), so the script continues exactly as it does after a press. Prefer that to faking a
     key press.
   - don't draw the window at all (not even for one frame);
   - the player has control back as soon as the script returns it, with no wait.
   Check what the confirm does besides closing (a sound, a flag, the script's next step) and keep it.
   "Control within two frames of the window" is not reachable on the game's own path: after the close the native's
   poll and the chest script's last steps take about four updates. The lead agreed (2026-12-04) to measure window →
   control with the toast and press → control in Classic; the gain is that nobody waits to read and press.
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

## What slice 1 found and built

- **Chests don't use the `0x37` variable.** A census of all 397 event scripts (`ffx script disasm`) finds the field
  reward native `0x015b` (`0x0085a8a0`) in 694 calls in 128 scripts (by constant treasure: item 405, equipment 199,
  key item 44, gil 34). In one update it gives the treasure (`MsFieldItemGet`, `0x00798fd0`; equipment through
  `MsAddEquipment`, `0x007ab910`, 0 when the inventory is full), picks its text (`TkBtlEndGetText`, `0x008bda60`:
  `0x4016` equipment, `0x4017` key item, `0x4018`/`0x4019` item, `0x401a` gil, `0x401d` the default) and opens the
  window (`Native_MsgOpen`, `0x00858b50`). Its poll then waits for the window to close; with equipment that did not
  fit it opens the discard menu next. Its text variables are kinds 0 and 1.
- **The rule** (`native/ffx-unity-core/src/abi/pickups.rs`): a bank 0 window opened in the update in which the
  treasure was given and one of those reward texts picked. What was given comes from the spoils record the native
  fills (`0x02310ea0`; the same memory as `EVENT_REWARD`), the name from the game's tables in the game's language.
  No text is matched. Covered: every `0x015b` call, i.e. chests and NPC or event gifts given through it. Not
  covered: the ability teacher `0x0216` (text `0x401e`, no treasure), `0x01a7` (gives without a window), and
  windows a script opens itself after a silent grant.
- **The close** is the one a confirm makes the poll call: `Msg_CloseWindow(window)` (`0x008640f0`), as an
  `enqueue_boundary_job` when Unity takes the claim (the next frame boundary). The sound and the script's next step
  are the native's own; nothing else differs from a press.
- **Never drawn:** the core keeps, per snapshot update, which windows are hidden (from the snapshot after the open
  until the record shows another text or is free); `MessageView` skips them.
- **Setting:** Game page, "Item pickups: Toast / Classic message" (`UserSettings.ClassicPickups`, default Toast).
  `--pickups=toast|classic` forces it for a run; `--look=classic` means Classic unless `--pickups=toast`.
- **Self-check:** `--selftest-pickup --devsave=6 [--pickups=toast|classic] [--pickup-shots=DIR]` asks the beach
  chest (worker 16 of `bsil0000`, treasure 9: two Antidotes; already opened in save 7) for its talk entry, logs the
  updates of the window, the close and control, checks the window is hidden in every snapshot it is open in, the
  inventory, and that asking again gives nothing. It stops within 5 s of no progress. With `--pickup-shots` it also
  opens the beach's key-item chest (worker 15, treasure 268, the Moon Crest) and takes the pictures;
  `--pickup-bench --pc-menu-metrics` (a GPU run) ends with the feed's cost.
- **Measured** (x-left, save 6, 2026-12-04): Toast, the window opened in snapshot 2038, was closed at the next
  boundary while still opening, gone in 2040; control in 2043, 5 updates after the window (6 in German). Classic, a
  press as soon as the text was shown (2053): closed in 2061, control in 2065, 18 updates after the window and 12
  after the press. Both give two Antidotes and nothing on a second try. The feed's GPU cost: empty and three-row
  windows alike at 1.85 ms GPU, 3.2-3.4 ms a frame (others 2.8% of the GPU, shader clock 800 MHz throughout).
- **Not covered:** `0x01a7` (gives silently, 7 calls in 5 scripts; a toast for it needs its own rule) and the
  ability teacher `0x0216` (left as the game shows it). **Untested:** the equipment-full discard menu after a chest
  (no developer save near a chest has a full equipment inventory); the core reports it (flag 2) and leaves the
  native's own tail to open the menu.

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
