ready 9a2fe7f44

B330 damage-number-linger (bug 1013): damage numbers keep their ×1 time at ×2-×8. ffxu-dev 421348c11 merged, clean. Evidence: `.scratch/damage-number-linger/`.

**Measured** (x-left, battle `6,0,0`, devsave 7, the first number's on-screen time):
- Before f8b92c6c5: ×1 950 ms; ×2 468, ×4 269, ×8 0 (one frame): FAIL.
- After, final build ba14c7202, GPU exclusive: ×1 986 ms, ×2 1008, ×4 1014 (+2.8 % on ×1), ×8 1165, all PASS (`span=1014ms frames=136 clock=959ms held=55ms` at ×4). The number's own clock is 0.95-0.98 s at every speed; the rest is `held` (a stalled game thread, 190 ms at ×8), which holds the game's own number at ×1 too. An earlier ×4 run: 1253 ms, 301 held.

**Rule** (`BattleHudView`): at ×1 and below nothing changes. Above ×1 every number (digits, MP, Miss, Immune, Overkill) runs on FFXU's real clock (`Time.unscaledDeltaTime`, 29 ticks as at ×1); once the game drops it, FFXU's copy stays to its life. A new number stacks above the old; at most 32 copies, oldest first. A room change, the battle's end and the look switch clear them; no update for 0.05 s (pause, load) holds them.

**The class**: a census of `Runtime/UI` finds no other pop-up timed in game ticks. Follow-ups on other paths: the status line ("Stole Grenade!"), the Sensor box, the Overdrive windows (the game's own buffers). B320's boss-bar floats already use real time.

**Allocations** (Do 4, `ALLOC` line, `AllocCounter`, every thread): final build, ×1, ×2, ×4: every steady frame (130, 133, 134) reads 0 B; ×8: one frame builds a third number's label (4096 B), one steady frame holds 240 B at that birth, 158 read 0. A label's first hide costs 240 B once, later ones nothing. EditMode: profiler 0 on a steady frame; the counter 30 of 30 frames.

**Tests**: the rule's tests fail before (5 pass, 18 fail at 0944203e4) and pass after (23/23 at db266bfa3; 24/24 with the look-switch fix, 23/24 without it). The brief's filter: 138/138 at ba14c7202. `tools/unity.sh check`: ok. Sweep 7 15 27 on the final build: 3/3 exact.

**Not run**: ×16 live, the Classic look live, an IL2CPP player.

Owner check: try in build NNN: a battle at ×2, ×4 and ×8: damage numbers stay about a second, as at ×1, a new one stacking over the old; Esc holds them; they go at the battle's end.
