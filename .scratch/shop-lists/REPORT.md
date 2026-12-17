ready 1f28ba06e

lane/shop-lists, ffxu-dev merged at 09426d040.

**Hints (abbf4ec5c).** FFXU's hint lines are templates (`HintLine`) drawn as badges (`Ui.Hint`) for the player's device and bindings. `HintLineTests` reads the sources: no hint literal names a bare key.

**Paging (492ccec0c).** The raw Page Up/Down key reached the game as L2/R2, which pages the game's window, not FFXU's (rows 2-9 stuck at the top, row 80 never shown). `ListPager` is the rule: a page moves FFXU's window by its own rows, the cursor keeps its row, and past an end the window is the full first or last page. Equipment and the Items gear list read the key first (`GameInput.ReadPagePress`), show the page at once and walk the game's cursor to its row, by page key or steps, whichever is sooner.

**Shop batch (492ccec0c).** `ShopDriver` walks single-column lists the same way (marked batch, far-row click); no direct cursor write exists.

**Lua or C#:** C#: input is intercepted before the game's poll; the window is a UI Toolkit model.

**Tests.** `ListPagerTests` (34): the rule, the game's list window as a model, the walks, the real Equipment and Items drivers at both ends. After the merge: `unity.sh check` ok, filtered EditMode 460/460, `check-test-filter` ok, full EditMode 5980: 5938 passed, 41 skipped, 1 failed (`NativeExportsTests`: the lane's plug-in predates the merge; its rebuild waits on the build lock, result in `.scratch/shop-lists/native.out`).

**Live** (x-boss headless, devsave 55, O'aka XXIII weapon shop, 55 rows; three run pairs, same numbers). Pages: 6 R2 taps to the last page, 6 L2 back to the first. PASS. Batch of 30 rows (the inventory has 40 sellable): one tap a row 17.9 s, 0.60 s a row; page jumps then steps 13.8 s, 0.46 s a row, 23% less. First walk of 18 rows: 2.94 s to 0.84 s. A row without a window scroll 0.35 s, with one 0.47 s; the sale dominates a batch of neighbouring marks.

**Not verified, follow-ups**
- Two-column game lists (Items usable, Abilities, Overdrive) and target windows keep the raw page key: the game's grid paging was not read. The Shop is right by construction.
- Equipment and Items page keys: no live run. A 37-row batch needs 48 sellable rows; devsave 55 has 40.
- Per-row tap counts in the self-test log can lag a row (press counter); cursor, window and time are the game's state. Frame cost not measured.
