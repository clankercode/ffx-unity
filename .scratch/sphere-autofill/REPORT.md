ready 7f13f42f0

B508 — Auto-fill beside Move & Sweep, or G when unbound. Preview the route, gains, cost, stock, keys and protected locks before confirming. Pause/Resume, Stop, Cancel or Esc. C# reuses the FXSB reader, route renderer and paced Move/Use driver. Planning runs off-thread on a private snapshot. No game-memory writes.

Greedy gains per S.Lv with one-hop look-ahead, simulated travel discounts and stock; not globally optimal. Only use a key if held ≥ locks of that level on the whole board and budgeted comparisons show additional gains. Native Yes/No already shows the proposed landing and travelled links, but the charge is pending. Check that proposed state and price before Yes and the committed result after each operation. Simulated route or price changes trigger No.

Checks (lane-specific `FFXU_XLEFT_DIR` per brief):
```
F='SphereGrid|SphereGridView|SphereGridUpgrade|SphereStock|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests'
python3 -I tools/check-test-filter.py "$F"
tools/unity.sh check
tools/unity.sh test EditMode "$F"
tools/unity.sh build linux64
python3 -I tools/check-privacy.py
tools/xleft.sh --host x-boss sync
tools/xleft.sh --host x-boss run --headless --fresh --timeout 120 --size "$size" -- --mute --devsave="$save" --assume-focus --selftest-sphere-grid=autofill --sphere-shots=shots
```

Filter, compile and Linux build OK. 170/170 EditMode passed including 15 Auto-fill cases (initial red: 8 failures). One earlier isolation teardown inconclusive during unrelated player activity; both subsequent XML roots Passed. Ultrawide per-cursor PNGs distorted input timing (14 item-list captures before 5 s timeout); control passed without captures. Now capture only the preview and track menu/cursor progress.

Inspected evidence in `.scratch/sphere-autofill/` with matching `.log` files, `checks.log` (red/green results) and `build-waits.md` (timings). Developer save 108 had zero available levels across all seven characters.

- `1280x720-109.png`, `2974x1338-109.png`: five highlights, Lv.4 protected (1 key, 7 locks). Both PASS: activated=5/5 spent=6/6 stock=True end=498/498; Power 1, Mana 2, Speed 2.
- `1280x720-27.png`: seven moves, all four lock levels protected. PASS: activated=10/10 spent=13/13 stock=True end=133/133; Power 3, Mana 2, Ability 5.

No live route needed keys; keyed playback tested synthetically. Both boxes cleaned.
