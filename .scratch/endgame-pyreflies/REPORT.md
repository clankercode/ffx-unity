ready 32bdb1547

B581 endgame-pyreflies. Battles via `--battle=F,G,N`, no room warp.

**Cause.** BFA dies as a held fallback: its body is gone when the death fires, so the sampler got 0
points and the count fell to the fallback 12.

**Fix (every big body).**
- A held death keeps its slot's last body sample (`KeepBody`/`TakeKeptBody`); cutscene deaths too.
- Cap 64 → 200 a death (`CountForRadius`: 12 to r 10, +4 a unit, 200 at r ≥ 57); 400 on screen in all.
- Near camera: each ribbon held to 80 px half-width (flash 160) on a 540-line screen, light dimmed by the
  same ratio and faded to 0 at the near plane; jobs and managed share `NearCap`/`NearFade`.
- `TurnMinSegment`: sub-rounding segments set no turn (closed a 0.55 px jobs/managed gap).

**Census** (devsave 110, `census3/*.tsv`, 33 boss battles, one per fresh run, all PASS):
76 bodies; the 24 with radius ≥ 23 rise from the old cap 64 to 71-200, none fall: Sin fins/core and
Oblitzerator 200, Evrae 190, Omnis 184, Altana 174, Gui 170, Dark Anima 140, BFA 139, Penance 134.
(`flies_before` is the old rule on a live body; held deaths like BFA really got 12.)

**Clips** (x-left, 60 fps, before | after, in `.scratch/endgame-pyreflies/clips/`):
- `far-before-after.mp4` / `-1.5s.png`: BFA-size burst (r 42), 64 → 140 flies.
- `near-before-after.mp4` / `-1.5s.png`: camera inside a 200-fly swarm; ribbons held to the cap.
- `bfa-before-after.mp4` / `-1.5s.png`: real BFA kill, black under the game's death fade;
  `bfa-{before,after}.log` say 12 → 139 flies.

**Cost at 200 flies** (x-left `--exclusive`, one r-57 burst held, 1861×1024, `cost/{before,after}.log`):
GPU +1.16 ms (mean/p95/p99 4.68/4.97/6.33 vs 3.52/4.45/4.48); before
(64 flies) +0.33. Main work flat (3.11/3.75/4.50 vs 3.18/3.78/4.59); render thread flat
(0.93/1.21/1.46 vs 0.91/1.26/1.45).

**Checks** (after merging ffxu-dev). Compile ok; EditMode `PyreSmoke|FxSandbox|CutsceneDeaths` 86/86; linux64 build ok;
sweep 7 15 27: 3/3 PASS, exact map/update (mean RGB diff median 6.895, worst 9.258).

**Decisions.**
- BFA clips use the post-Yunalesca developer save via `--loadpack` (devsave 110 loses to BFA).
- 200 is the cap (brief's 100-200); BFA measures r 42 → 139.
- 400 on screen so two big deaths both get 200.
- Census: entries joined with `+` (tmc drops text after `;`); it now fails unless every battle gives
  bodies, and runs one battle per player (a devsave reload after a battle can hang the game script).
