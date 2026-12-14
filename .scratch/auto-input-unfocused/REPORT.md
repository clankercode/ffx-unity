ready 5c5cac951

**Census.** A run the player started goes on; a click's answer waits.

Owner | stopped unfocused before | goes on now
---|---|---
Sphere Grid driver (switch, move, use, sweep: bug 1321, panel row) | yes | yes
Cloister skip's Confirm | yes | yes
Blitz auto Tech Copy's Confirm | yes | yes
Opening logo skip; a load's way out of menus | yes | yes
Cutscene skip (B322), `--loadpack`; auto battle is the game's own | no | unchanged
Click answers: menu walks, Arena, Formation, PartyPicker, pages, Shop, battle clicks, hints | yes | no (bounded to 2 s)
Click-to-move's stick | yes | no

**Fix.** `AutoInputHold.Sync(host, want)`: a view asks each tick; held while wanted, let go when not or on close, retaken after a host drop. Owners: `SphereGridView`, `CloisterView` (`CloisterRules.SendsInput`), `Ui` (`BlitzAutoTechCopy.SendsInput`), `OpeningView`, `SaveController.TickPending`. The host logs `ffx input: FFXU's own input held by …` / `let go by …` on each change, and switches its own input off if the UI tick fails twice. The player's keys stay behind B322's gate.

**Tests.** Merged ffxu-dev, clean. `AutoInputRunTests`, 17 (0 B per ask, `AllocCounter`). Old rules planted: 8 faults in one run fail 10 tests (`logs/plant-results.txt`). Check ok; the brief's filter plus `AutoInputRun|Opening|LoadAnywhere|SaveController`: 323/323.

**Live, x-left** (player 936cad02e). Windowed, devsave 109, `--selftest-sphere-grid=upgrade --grid-unfocused`: `held by the Sphere Grid`, `the window lost the focus one tick after the sweep started`, `the whole sweep ran with the window unfocused: 11.49 s, 1168 Unity frames`, `let go by the Sphere Grid`, `PASS (… litDelta=3)`; focused: same. `--grid-plant-hold` (headless): `FAIL (… the sweep holds no auto input)`. Windowed, devsave 71, cloister skip `--cloister-unfocused` (306→226): `PASS: the skip ran 4.25 s with the window unfocused … auto input held`. `--cloister-plant-hold`: `FAIL: … the skip held no auto input`.

**Not run live.** Tech Copy, logo skip, load's way out: no self-test. Bevelle's skip sends no Confirm (0 taps): cloister taps: EditMode only.

**Sweep** 7 15 27: 3/3 PASS, exact.

**Follow-ups.** A click walk's queued arrows pile up unfocused and fire on refocus (`MenuList`, unchanged). Click-to-move unfocused: the owner's call. No per-frame lease: a view that stops ticking unclosed keeps its hold until the host fails. Lua: nothing exposed.

**Owner check:** try in build 178+: start a Sphere Grid sweep and click another window: it runs to the end; F12 names `the Sphere Grid` meanwhile. Cloister skips and Tech Copy go on too.
