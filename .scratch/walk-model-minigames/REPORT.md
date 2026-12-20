ready 40a5900d3
B573: the chosen walker stays through Sin's challenge loop, room walk-ins and the dismounted chocobo stop.

Fixes (WalkModel.Decide, the class not the room):
- The leader is carried by id/slot through a walk-in after a room change (field moves, ≤90 ticks, never after
  battle): the new room no longer shows Tidus first.
- Challenge-loop states (reason 7, sins05) no longer drop the walker: no flicker.
- Fail-first WalkModelTests (walk-in carry, challenge loop, battle aftermath, fade); `TheOldRuleDrewTidusOnASinWalkIn`
  pins the old rule.

Checks: compile ok, filter check ok, EditMode PASS (test2), sweep 7 15 27 3/3, worst 9.3/255.

Live (devsaves 110 sins09, 82 nagi00; x-left):
- sins05 324 Rikku: entry 213/213, walking 1157/1157 as the walker, 0 flips. HD Auron: 172/172, 920/920, 0 flips.
- nagi00 223 Rikku (dismounted): walking 1435/1435, 0 Tidus frames, 0 flips.
- Warp 327→204 Rikku (native map jump, as B66 room-warp): entry 141/141, walking 1885/1885, 0 flips.
- Walked exit 327→204: Rikku 15 walks/15 pushes, no room change in 60 s, 1818/1818 walker
  frames; Tidus (walk model off) 15/15, no room change in 60 s. Both fail alike: the walker does not block the exit;
  the path cannot reach Sin's one-way event-line trigger (B579).
- The warp is a different load path from a script exit: no event-line trigger, no walk-in, no story flag. The walked
  204 transition stays an owner check.

Chocobo: keep the walker while dismounted; riding is a follow-up. Mounting runs ChrLoadAlias(f051) + ChrSetChocobo(1)
on the player worker, so the leader's own model becomes f051 with the rider built in: there is no c001 to swap.
Riding today (devsave 82, worker 20 by id, Rikku chosen): the leader turns f051 (status "story"), the game's Tidus
rides the race (4058 frames handed back before the 90 s cap).
Follow-up needs: detect the mount (chr+0x198 bit 2 / leader model f051), find f051's seat bone, hide its rider
sub-mesh, parent the chosen rig to the seat with a sitting pose retargeted from the rider's bones (B132 retarget
layer). Size: medium, one Opus lane, about a day.

Lua-first: a per-frame renderer choice in StateView3D, so C#; status strings stay in main.lua; no new Lua API.

Pictures (.scratch/walk-model-minigames/):
- sin-rikku/shots/room-327-rikku.png, room-324-rikku.png
- sin-auron-hd/shots/room-327-auron.png, room-324-auron.png
- calm-chocobo/shots/room-223-rikku.png
- warp-rikku/shots/room-327-rikku.png, room-204-rikku.png
- exit-rikku/shots/room-327-rikku.png; exit-tidus/shots/room-327-story.png
- ride2-rikku/shots/census-w20-3-end.png (riding today), census-w20-swap-f051.png, census-w20-1-touch.png

Left in .scratch: run folders (logs, shots), REVIEW.md, build/test/sweep logs, live*.sh. Boxes cleaned.
