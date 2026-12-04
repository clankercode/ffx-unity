# Ragdolls (lane R5)

A KO'd party member in battle is drawn as a physics ragdoll. FFXU only draws differently: the game runs as in Classic.

- **The rig** (`RagdollPlan`, `RagdollRig`) is made at run time from the model's own skeleton and skin:
  - bones are grouped into 10 to 15 bodies by the skin area each carries;
  - each body gets a capsule fitted to its part of the skin;
  - each joint is limited by where it sits in the tree (trunk, limb root, limb middle, end).
  - The bodies live outside the model's hierarchy and set its bones each frame (`StateView3D.BodyOverride`).
- **Falling** (`RagdollDirector`): when FFXU's battle view says a party member is KO'd, its body falls from the pose it was drawn in, with the game's own motion and a stagger away from the fiends. The floor is a plane at the party's feet. Soft bounds keep the body inside the arena; a body that sinks through the floor is lifted back.
- **Staying down:** the game's pose and place are ignored while KO'd. The body stays drawn while the game runs the fighter off or hides it for an aeon. Its weapon stays in its hand: it keeps the pose it had at the fall and moves with the drawn hand, also on the way back, so it lands in the game's hand at the hand-back (the check measures its jump).
- **Pushed:** other characters near a body get kinematic capsules on their posed bones (fiends, aeons, standing fighters), so walking or landing on it shoves it. An aeon's landing pushes the bodies near it outward and tumbles them: the moment its drawn body comes down near the floor and stops, not the moment the game places it. So does a big hit: a new damage number of 1000 or more, or any of an aeon's.
- **Back:** when the KO clears, the body gets up from the ground where it lies (its lowest bone stays on the floor as it rises) and blends into the game's own run. It runs to the game's position, then blends into the game's pose. The run is the game's own: the pose the game gave that fighter while it ran (the run-off for an aeon, a run in to attack), kept in memory. With no run of it seen yet, the body hops instead. The whole way back takes at most 1.55 s, about the game's own revive. If the game needs the fighter sooner (its command window, its action, an action on it), the rest takes at most 0.25 s. The game never waits.
- **Time:** `Physics.simulationMode = Script`. Physics steps 1/60 s for each 1/60 s of the game's own clock, the snapshot's `GameTime` (`RagdollClock`). It doesn't step while the game is paused, and goes 1.5 times as far at ×1.5. It doesn't count updates: on the real clock one update carries one game tick or several. The drawing goes between the last two updates, as the characters do.
- **Scale:** the game's units are about 10 to a metre (a fighter is about 18 tall). Gravity, contact offset, sleep and bounce thresholds and the depenetration speed are set for that.
- **Cost:** nothing runs while no one is KO'd. While someone is, nothing is allocated a frame. A rig is made once per fall; a pusher once per character.
- **The game is never changed:** `RagdollTests.TheRagdollsOnlyReadTheGame` reads the compiled code of this folder. It fails on any use of the native game (`FFXU.Interop`), the host's input, pause or capture, or a saved setting.
- **Settings:** "KO'd fighters: Ragdoll / Classic" (Game page), `--ragdolls=on|off`; `--look=classic` always keeps the game's own behaviour.
- **Check:** `--selftest-ragdolls` (docs/dev-tools.md, "Ragdoll check").
