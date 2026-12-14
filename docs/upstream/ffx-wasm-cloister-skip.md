# Cloister of Trials skip: differences and fixes relative to `ffx-wasm`

FFXU's Cloister of Trials skip (`native/ffx-unity-core/src/cloister.rs`) started from the
`ffx-wasm` implementation in `runtime/web/games/ffx.js` at commit `6488439`. During lane B38
(`cloister-all`), we disassembled all six Cloister of Trials event scripts (`bsyt0100`,
`klyt1000`, `djyt0600`, `mcyt0500`, `bvyt1100`, `dome0700`) plus Baaj Temple (`bjyt1000`,
map `196`) and tested every cloister skip live. This note records each difference and fix so
`ffx-wasm` can be checked against the same findings. For the full per-cloister reference (every
script entry, write order, entrance, precondition, and VA), see
[docs/cloisters/README.md](../cloisters/README.md).

## 1. The three missing Destruction Sphere chests (Kilika, Djose, Macalania)

### What `ffx-wasm` does
`runtime/web/games/ffx.js` (commit `6488439`) only defines `chest` entries for Besaid
(`w16 e2`, `save+0xc5c` bit `0x01`), Bevelle (`w16 e8`, bit `0x10`), and Zanarkand
(`w32 e2`, bit `0x20`). Kilika, Djose, and Macalania have `chest: null` with the note that
only chests whose worker reads the `save+0xc5c` bit at room load are included.

### What FFXU found and does instead
Disassembly of `klyt1000`, `djyt0600`, and `mcyt0500` shows all three chests have normal
level-2 check entries that award their Destruction Sphere prize and set both their Anima bit
in `g_SaveData + 0xc5c` and a separate per-room opened flag (which each chest's room-load
entry checks so the chest stays open on revisit):

| Cloister | Map / Script | Chest entry (`lv 2`) | `takara` / Prize | Anima bit (`save+0xc5c`) | Per-room opened flag (checked on room load) | Script behaviour / quirk |
| --- | --- | --- | --- | --- | --- | --- |
| **Kilika** | `108` (`klyt1000`) | `w7 e2` | `#19` Red Armlet | `0x02` (bit 1) | `save+0x2b8 & 0x20` (`st0 +0xcc`, checked in `w7 e1`) | No position guard. Sets `save+0x2b8 \|= 0x20` and `save+0xc5c \|= 0x02` after `GiveEventReward` (`0x015b`). |
| **Djose** | `214` (`djyt0600`) | `w24 e2` | `#484` Magic Sphere (`0x2059`) | `0x04` (bit 2) | `save+0x47f == 1` (`st0 +0x293`, checked in `w24 e0`) | **Write order**: sets `save+0xc5c \|= 0x04` **before** `0x015b`, and sets `save+0x47f = 1` **after** `0x015b`. Guard at `0xbad6` is `0 && (tidus.y < 75)` (always false). |
| **Macalania** | `239` (`mcyt0500`) | `w19 e2` | `#485` Luck Sphere (`0x205e`) | `0x08` (bit 3) | `save+0x480 == 1` (`st0 +0x294`, checked in `w19 e0`) | **Two quirks**: (1) Same **write order** as Djose (`save+0xc5c \|= 0x08` **before** `0x015b`, `save+0x480 = 1` **after** `0x015b`). (2) **Floor-height guard (`0xd13b..0xd158`)**: calls `Native_GetWorkerPos(0, &x, &y, &z)` and exits immediately (`end`) if `1 && (y < 75)`. |

Two concrete pitfalls affect any port (including `ffx-wasm`) that adds these three chests:

1. **Polling only `save+0xc5c` races with Djose and Macalania's reward window and room flag.**
   Because `djyt0600 w24 e2` and `mcyt0500 w19 e2` set `save+0xc5c` *before* calling
   `GiveEventReward` (`0x015b`) and only write `save+0x47f` / `save+0x480` *after* `0x015b`,
   polling only `save+0xc5c` can see the bit flip while the chest script is still paused inside
   `0x015b` and before the room-load flag is written. FFXU's `read_live` requires **both** the
   Anima bit (`save+0xc5c`) **and** the per-room flag (`0x2b8 & 0x20`, `0x47f & 1`, `0x480 & 1`)
   to be set (plus no open message window for 300 ms) before advancing to trial step 0.
2. **Macalania `w19 e2` silently exits from the entrance because of the `y < 75` height guard.**
   FFX field space is Y-down: Tidus enters Macalania Cloister on the upper floor at `y ≈ 0.1`,
   whereas the Destruction Sphere chest is on the lower floor at `y ≈ 76`. Calling
   `AtelRegistSignal(0, 19, 0, 2, 2)` from the entrance hits `0xd13b..0xd158` (`y < 75`) and
   immediately executes `end` without opening the chest. Before requesting `w19 e2`, FFXU
   verifies `w19`'s entry-table slot 2 (`block + header.entry_table + 8`) equals the exact
   disassembled offset `0xd13b`, temporarily rewrites it to `0xd159` (the `popa_jz` target right
   after the guard, start of the chest body), sends the signal, and restores `0xd13b` on the
   game thread as soon as the chest opens or the skip stops in the same room (re-verifying the
   slot address under `CTRL0`, and dropping the patch without writing if the room, event script,
   or script block changes first).

### How it was checked
- **Script disassembly**: Full bytecode inspection of `bsyt0100`, `klyt1000`, `djyt0600`,
  `mcyt0500`, `bvyt1100`, and `dome0700` from the shipped PC VBF archives.
- **Unit tests** (`native/ffx-unity-core/src/cloister.rs`): Verified all six Anima bits cover
  `0x3f` uniquely, dual-flag chests do not mark open or advance on `save+0xc5c` alone until
  the room-load flag is also written, and Macalania's entry-PC override refuses mismatches and
  restores `0xd13b` safely.
- **Live runs with save state read back** (all three passed with `"Skip it + Destruction Sphere"`):
  - **Kilika (`108`)**: `w7 e2` → `w37 e4`; `room 108 → 45`, `save+0xc5c 0x01 → 0x03`,
    `save+0x2b8 & 0x20` set (`roomFlag=True`), prize `Red Armlet`, speed restored to `1.00`.
  - **Djose (`214`)**: `w24 e2` → `w6 e6` → `w66 e4`; `room 214 → 90`, `story 995 → 998`,
    `save+0xc5c 0x03 → 0x07`, `save+0x47f == 1` (`roomFlag=True`), inventory items `27 → 28`,
    prize `Magic Sphere`, speed `1.00`.
  - **Macalania (`239`) — historical B38 run (superseded by B268/B301 below):** `w19 e2`
    (`0xd13b → 0xd159` override active and restored) → old `w35 e4` → `w45 e4`; `room 239 → 80`,
    `story 1545 → 1550`, `save+0xc5c 0x07 → 0x0f`, `save+0x480 == 1` (`roomFlag=True`), inventory
    items `39 → 40`, prize `Luck Sphere`, speed `1.00`.
  - **Macalania (`239`) — current B301 run:** `w19 e2` (`0xd13b → 0xd159` override active and
    restored) → `w44 e4`; `room 239 → 106` (Great Hall, entrance 1), `story 1545 → 1545` and
    `1550 → 1550`, `save+0xc5c 0x07 → 0x0f`, `save+0x480 == 1`, items `39 → 40`, prize `Luck Sphere`.
  - **Correction (FFXU lane B268):** `w45 e4` is the antechamber door the party came in by (`room 80`,
    entrance 0); the way on after Seymour is `w44 e4` → Great Hall (`room 106`, entrance 1), where the
    escape continues (`mcyt0200 w35 e11` writes 1557). FFXU now sends `w44 e4`. The cloister is also
    walked through already solved on the way in (story 1530).
  - **Correction (FFXU lane B301):** `mcyt0500 w35 e4` (`1542 <= story < 1550`) is **not** the trial's
    completion — it is the ice-bridge collapse intro cutscene that shatters the bridge and sets `story = 1550`.
    At `story = 1550` the trial is still unsolved (solving sets `save+0x486 = 1` without changing `story`);
    the story advances past the trial only when leaving via `w44 e4` into Great Hall (`106`, where
    `mcyt0200 w35 e1` runs the escape for `1545 <= story <= 1552` and `w35 e11` writes `1557` → road `153`).
    FFXU now treats `1542 <= story < 1557` as Macalania's unsolved window and sends `[w44 e4]` directly
    (matching Kilika's `[w37 e4]` and Bevelle's `[w56 e4]`), so both `1545` (before the bridge collapses)
    and `1550` (after it collapses) offer and skip cleanly.
    Separately, `CutsceneSkip.HasBlockingMenu` previously checked `Menus.BattleWindow != 0` without gating
    on `World.Battle`; because FFX leaves `BTL_WINDOW_OPEN` non-zero after a battle (such as Seymour),
    that suppressed the cloister offer (and cutscene skip) across all six cloisters after any fight.

## 2. Baaj Temple Anima counting verification

### What `ffx-wasm` does
`runtime/web/games/ffx.js` (commit `6488439`) checks bits of `g_SaveData + 0xc5c` (`0x01`,
`0x10`, `0x20`) for the three chests it supported.

### What FFXU found and does instead
Disassembly of `bjyt1000.ebp` (map `196`, Baaj Temple — Anima Sanctuary) confirms that Baaj
checks **only** bits `0..=5` of `g_SaveData + 0xc5c` (`st0 +0xa70`):
- `w33 e2` (Besaid): `0x01`
- `w30 e2` (Kilika): `0x02`
- `w31 e2` (Djose): `0x04`
- `w34 e2` (Macalania): `0x08`
- `w32 e2` (Bevelle): `0x10`
- `w35 e2` (Zanarkand): `0x20`

When all six statues activate, Baaj sets `save+0xc5c |= 0x40` and removes the barrier to the
Chamber of the Fayth. No other counter or save byte is read for Anima. Running each cloister's
own chest entry writes the exact `save+0xc5c` bit, the room's own opened flag, and the real
`takara` reward.

### How it was checked
- **Script disassembly** of `bjyt1000.ebp` (map `196`) and every `storage-0` write in all six
  cloister scripts.
- **Live runs** across all six cloisters confirming each bit (`0x01`, `0x02`, `0x04`, `0x08`,
  `0x10`, `0x20`) flips cleanly and `Zanarkand` reaches `save+0xc5c == 0x3f`.
- **Owner confirmation (2026-12-14, `docs/lanes/OWNER-CHECKS.md` item 35):** skipping every cloister
  with its Destruction Sphere unlocks Anima at Baaj Temple.

## 3. Bevelle chest missability note

### What `ffx-wasm` does
`runtime/web/games/ffx.js` (commit `6488439`) allows skipping Bevelle (`306`) either with or
without `w16 e8` (HP Sphere, `save+0xc5c |= 0x10`), matching the other cloisters.

### What FFXU found and does instead
In normal play, Bevelle Cloister cannot be revisited, and `w16 e8` blocks the exit path so the
HP Sphere (and bit `0x10` for Anima) is effectively unmissable. (The second chest in Bevelle,
`w17 e7` Knight Lance, is optional and sets no Anima bit.) FFXU keeps Choice 1 ("Skip it +
Destruction Sphere", default cursor) and Choice 2 ("Skip it") consistent across all six
cloisters; players who explicitly pick Choice 2 in Bevelle will leave bit `0x10` unset, as in
`ffx-wasm`.

### How it was checked
- **Script disassembly** of `bvyt1100.ebp` (`w16 e8`, `w17 e7`, `w56 e4`) and live runs of both
  Choice 1 (`chestBits 0x0f → 0x1f`, HP Sphere, items `49 → 50`) and Choice 2
  (`chestBits 0x0f → 0x0f`) in Bevelle (`room 306 → 226`).

## 4. Offer panel timing on direct save load (frontend-specific)

### What `ffx-wasm` does
`ffx-wasm` renders the game's own framebuffer directly from the host, so there is no separate
3D scene-import step after `g_SaveData` updates on save load.

### What FFXU found and does instead
When loading a save directly into an unfinished cloister from the title screen, `g_SaveData`
and `player_control` become ready before Unity's 3D map loader (`StateView3D`) finishes
importing and displaying the trial room, which caused the offer panel to flash briefly over the
title screen. FFXU gates the offer on `CloisterRules.IsSceneReady` (requiring
`!StartupPackPending && !MapChange && !SceneLoading && World.Map == Room` and
`StateView3D.Instance?.MapLevel == World.Level`).

### How it was checked
- **Live runs with screenshots** across all six cloisters (loading directly from title into
  unfinished cloister packs) confirming the offer panel only appears over the rendered 3D trial
  room, plus EditMode test `SceneReadyBlocksOfferUntilFieldMapMatchesLoadedScene`.

## 5. Zanarkand cloister skip stops before Spectral Keeper (lane B321)

### What `ffx-wasm` does
`runtime/web/games/ffx.js` (commit `6488439`) skips Zanarkand (`320`, `dome0700`) with steps
`[w39 e46 (done_story: 2775), w33 e2]` and stall tail `story = 2785, map = 318, entrance = 0`.
Because `w39 e46` checks local `v15 == 6` (the 6 tile/sphere patterns), it stalls at `story = 2767`
and the tail jumps straight into `dome0300` (map `318`, Chamber of the Fayth) at `story = 2785`.

### What FFXU found and does instead
Disassembly of `dome0700.ebp`, `dome0200.ebp` (map `317`), and `dome0300.ebp` (map `318`) shows
that a real solve sets `story = 2775` and exits via doorway trigger `w42 e4` into `dome0200`
(`Native_MapChange(317, 0)`), where `dome0200 w11 e1` (`v0 == 2775`) runs `w11 e2` and starts the
**Spectral Keeper** boss fight (`Native_7002_BtlLabelExe(0x02050000, 1)`, battle `dome02_00`,
`m129`). Winning Spectral Keeper writes `story = 2780` and jumps back to `dome0700` (`map 320,
entrance 1`), where `w33 e1` (`v0 == 2780`) runs `w33 e2` (post-boss lift cutscene → `story = 2785`
→ `dome0300`, map `318`).

Jumping with `w33 e2` / `tail { story: 2785, map: 318 }` skipped both Spectral Keeper and the
post-boss cutscene. FFXU now uses step 1 `w42 e4` and stall tail `story = 2775, map = 317,
entrance = 0` (`dome0200`), keeping the Destruction Sphere chest (`w32 e2`, Magistral Rod,
`save+0xc5c |= 0x20`) unchanged and leaving Spectral Keeper and `w33 e2` intact.

### How it was checked
- **Script disassembly** of all six cloisters and their destination rooms (`dome0100/0700/0200/0300`
  plus Besaid, Kilika, Djose, Macalania, and Bevelle — none of the other five skips a battle,
  state-setting cutscene, or save sphere).
- **Unit tests** (`native/ffx-unity-core/src/cloister.rs`) for Zanarkand's step table (`w42 e4`)
  and stall fallback (`story = 2775, map = 317, entrance = 0`), plus live `--selftest-cloister`
  verification in `dome0700` → `dome0200` confirming Spectral Keeper starts.
- **Owner confirmation (2026-12-14, `docs/lanes/OWNER-CHECKS.md` item 291):** the Zanarkand skip
  lands you in the Spectral Keeper fight.
