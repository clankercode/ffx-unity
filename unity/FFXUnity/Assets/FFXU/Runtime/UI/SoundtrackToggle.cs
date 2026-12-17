// FFXU (lane B517, soundtrack-toggle): the Audio page's Soundtrack row's live state and its native apply/poll seam.
#nullable enable
using FFXU.Interop;

namespace FFXU.Runtime.UI
{
    internal static class SoundtrackToggle
    {
        internal struct State
        {
            public int Value; // 0 Arranged, 1 Original
            public bool Available;
            public string Reason;

            internal static State Unavailable(string reason) => new State { Value = 0, Available = false, Reason = reason };
        }

        internal const string Base = "The save's soundtrack, as in the game's config menu.";
        internal const string AvailableText = Base + " Changing it switches the music now (the track restarts).";

        /// <summary>EditMode seam: when set, <see cref="Read"/> returns this instead of querying the native game.</summary>
        internal static bool ProbeSetForTest;
        internal static State ProbeForTest;
        internal static int ApplyCallsForTest;
        internal static int AppliedIndexForTest = -1;

        internal static void ClearForTest()
        {
            ProbeSetForTest = false;
            ProbeForTest = default;
            ApplyCallsForTest = 0;
            AppliedIndexForTest = -1;
        }

        internal static string Describe(State s)
        {
            if (s.Available) return AvailableText;
            string why = string.IsNullOrEmpty(s.Reason) ? "it cannot be changed now" : s.Reason;
            return Base + " Unavailable: " + why + ".";
        }

        /// <summary>The running game's state now: the save byte and whether the switch can run.</summary>
        internal static State Read()
        {
            if (ProbeSetForTest) return ProbeForTest;
            if (GameHost.Instance == null) return State.Unavailable("the game is not running");
            FfxGame? game = GameHost.Instance.Game;
            if (game == null || !game.SoundtrackState(out int value, out bool available, out string reason))
                return State.Unavailable("the game is not running");
            return new State { Value = value, Available = available, Reason = reason ?? "" };
        }

        /// <summary>Queues the switch; 0 when refused at once or no game.</summary>
        internal static long Apply(int index)
        {
            if (GameHost.Instance == null) return 0;
            FfxGame? game = GameHost.Instance.Game;
            return game == null ? 0 : game.SoundtrackApply(index != 0);
        }

        internal static FfxGame.GrantState Poll(long ticket, out bool ok, out int saveByte, out string error)
        {
            ok = false; saveByte = -1; error = "";
            if (GameHost.Instance == null) return FfxGame.GrantState.Unknown;
            FfxGame? game = GameHost.Instance.Game;
            return game == null ? FfxGame.GrantState.Unknown : game.SoundtrackResult(ticket, out ok, out saveByte, out error);
        }
    }
}
