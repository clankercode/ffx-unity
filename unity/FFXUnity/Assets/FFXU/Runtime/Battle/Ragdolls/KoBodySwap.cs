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

        internal static Act For(bool battle, bool ko) => battle && ko ? Act.KeepDormant : Act.Release;

        /// <summary>Whether the kept-dormant body is rebound to its actor's row now. rowBack: the row is present and
        /// the slot not petrified; drawn: the game is actually drawing the row again (the pre-review gate ignores it;
        /// the next commit requires it — see AKeptBodyIsNotReboundWhileItsRowIsStillHidden, which fails on this).</summary>
        internal static bool Rebind(bool battle, bool ko, bool rowBack, bool drawn) => battle && ko && rowBack;
    }
}
