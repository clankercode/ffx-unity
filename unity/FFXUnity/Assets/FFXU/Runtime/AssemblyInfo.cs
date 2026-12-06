using System.Runtime.CompilerServices;

// The EditMode tests drive the PC menu's internal views (allocation and routing checks).
[assembly: InternalsVisibleTo("FFXU.Tests.EditMode")]
// Lane B62: the Lua mod loader (its own assembly, Runtime/Modding) reads the game's state and asks for speed, pause and
// quick saves through the runtime's internal views; the core never references it.
[assembly: InternalsVisibleTo("FFXU.Modding")]
// Lane C2: the shadow's lockstep holds the game at each boundary through the shared pause gate (HoldPause).
[assembly: InternalsVisibleTo("FFXU.Shadow")]
