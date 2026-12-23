// FFXU (lane B599, mp-field-read): what mod API 59 reads about the field, as plain rules the tests run by hand.
#nullable enable
namespace FFXU.Modding
{
    /// <summary>
    /// What the player is in the middle of (<c>ffxu.state.scene</c>), as the bits of a multiplayer Pose's state byte:
    /// several can be set at once, none means free to act. Bit 64 (typing) is a chat mod's own and never set here.
    /// </summary>
    public static class ModScene
    {
        public const int Battle = 1, Menu = 2, Cutscene = 4, Dialog = 8, Loading = 16, NoPlayer = 32;

        /// <summary>
        /// The rule. <paramref name="menu"/>: any menu, save screen or results page; <paramref name="messages"/>: the
        /// game's message windows are up; <paramref name="results"/>: they are the battle results page's (a menu, not a
        /// talk). A cutscene is a movie, or the player without the control and none of the other four to say why.
        /// </summary>
        public static int Bits(bool battle, bool menu, bool movie, bool control, bool messages, bool results, bool loading,
            bool hasPlayer)
        {
            bool dialog = messages && !results;
            menu |= results;
            int bits = 0;
            if (battle) bits |= Battle;
            if (menu) bits |= Menu;
            if (dialog) bits |= Dialog;
            if (loading) bits |= Loading;
            if (!hasPlayer) bits |= NoPlayer;
            if (movie || (!control && !battle && !menu && !dialog && !loading)) bits |= Cutscene;
            return bits;
        }
    }
}
