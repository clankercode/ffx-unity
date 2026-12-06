ready df315b56

# Lane B98 `msg-skip`

`lane/msg-skip` at `df315b56` (merged `ffxu-dev` `ecbba5ff`; review fixes `221dd8ec`).

## Lock found
Per-tick traces proved the 3–5 s lock is `TOTextScrollStep` (`0x008ded60`, 2 chars/tick) while `TOGetControlPadStatus` drops Confirm until `+0x2c==2`, compounded by `{01}` breaks (`atel_flags=0x80`): `MessageView` renders every page at tick 0, while FFX stalls at `+0x2e=2` until Confirm flips and re-crawls.
- **Kilika map 46** (`ptkl1300[6]`, `w4`, 76+90 chars, 2 pages): **85 ticks** (2.83 s @ ×1, 1.42 s @ ×2) + flip wait.
- **Besaid Village** (`bsvr0200[171]`, `devsave=8` `w20`, 212 chars, 4 pages): **111 ticks** (3.70 s @ ×1, 1.85 s @ ×2).
- **Besaid Beach** (`bsil0000`, `devsave=7` Keepa `w7`, 56 chars): **29 ticks** (0.97 s @ ×1, 0.48 s @ ×2).

## Seam, rule & setting
`native/ffx-unity-core/src/msg_skip.rs` (`ffxu_set_message_skip` / `FfxGame.MsgSkip.cs`) hooks `TOOpenWindowAndMessage`, `TOControlMessageWindow`, `Atel_RunCtrlWorkers`, `Atel_WindowsBusy`, `TOGetMessageStatus`, `TOGetControlPadStatus`, `SndGetStreamState`. Eligible unvoiced lines (`atel_type==0x3002`, no active voice; excludes timed captions `0x7043`/`0x70a9`/`0x2002`, choices, number entry, tutorials, battle, `0x0400`/movie-sub/dummy-ctrl) use `ceil(classic_ticks/10)` ticks plus a **0.15 s (150 ms)** floor. Confirm inside the lock finishes crawl (`HOLD_LOCK`); past lock+floor, `FAST_DISMISS` advances pages so FFX closes normally (no-op without press or Classic; script/flags untouched).

Setting: **Settings › Game › `"Message skip: Fast (1/10) / Classic"`** (default Fast; `--message-skip=fast|classic`). B91 host-settings Lua API hasn't landed (`ffxu.settings` is per-mod); hooks stay in Rust/C#.

## Live timings & 60 fps clips (`.scratch/msg-skip/`)
- **Kilika map 46** (`fast_ticks=9`; 1860×1024 60 fps upright):
  - ×1: Classic **2789.7 ms** (85 upd, `kilika-classic-1x.mp4`) → Fast **394.4 ms** (15 upd, `kilika-fast-1x.mp4`).
  - ×2: Classic **1753.0 ms** (64 upd, `kilika-classic-2x.mp4`) → Fast **239.8 ms** (10 upd, `kilika-fast-2x.mp4`).
- **Besaid Village** (`bsvr0200[171]`): Classic ×1 **4657.0 ms** → Fast **794.5 ms** (talk 2: 1037.8 → 213.1 ms).
- **Double-press & exclusions:** `devsave=27` `map=77` (`lchb1800` `w12`, unvoiced `0x3002`, ×2): 50 ms double-press closed Line 1, held Line 2 **606 ms**; 100 ms press hit `HOLD_LOCK` on Line 2 (`3/5` ticks, `49/150` ms, `crawl_finished=true`), held **601 ms**, then closed. Voiced (Gatta `0x2002`, 1993 ms) and choices (`flags=0x200`) stayed untouched.

## Checks & cleanup
- Native (`a7126714`): `clippy` 0 warnings; `test` **298/298** (6 in `msg_skip.rs`).
- Unity: `check` ok; EditMode **1491/1491** (7 GPU skipped) at `221dd8ec`; `MsgSkipTests` **5/5** at `df315b56`.
- Sweep (`7 15 27`, `a7126714`): **3/3 PASS** exact (mean 9.28, 6.903, 6.668).
- `check-privacy.py` clean; deleted owner save copies; `xleft.sh clean --all` on `x-left` (925M) and `x-boss` (328M). Kept `.scratch/msg-skip/`: `PROMPT.md`, `REPORT.md`, 4 MP4s.
