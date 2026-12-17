namespace FFXU.Runtime.Battle.Ragdolls
{
    /// <summary>B502: the party-swap rule for a KO'd member's body, decided from the game's logged state (see
    /// KoBodySwapTests). While the battle goes on, a still-KO'd member keeps its body (kept dormant and rebound when
    /// its actor row is back); without a battle, or once the member is up again, the body is released as before.</summary>
    internal static class KoBodySwap
    {
        internal enum Act
        {
            /// <summary>Keep the rig dormant; the body is rebound when the member's actor is back.</summary>
            KeepDormant,
            /// <summary>Release the body (revived, or the battle is over).</summary>
            Release,
        }

        /// <summary>Currently the director releases on a missing actor row whatever the state: the vanished body.</summary>
        internal static Act For(bool battle, bool ko) => Act.Release;
    }
}
