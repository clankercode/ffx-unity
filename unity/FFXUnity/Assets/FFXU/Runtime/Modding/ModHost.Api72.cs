// FFXU (lane mp-full-avatar-roster): mod API 72: Yunalesca, Cid, Maester Kinoc and Botta as members of set_leader_model,
// override_leader_model, members() and ffxu.field.figure, so all fourteen the other multiplayer versions have. No new call:
// what a mod's API decides is how many of WalkModel.Members there are for it. A choice row of ffxu.ui.settings holds 32
// choices from 72 on (ModHost.Api14.cs): fourteen people and their outfits are more than the 16 it had.
#nullable enable
using FFXU.Runtime;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>
        /// How many of <see cref="WalkModel.Members"/> there are for <paramref name="m"/>: the party's below API 71, with
        /// Seymour, Jecht and Braska at 71, all from 72 on. One a mod does not know is no member and no figure for it.
        /// </summary>
        private static int KnownMembers(Mod m) => m.Manifest.Api >= 72 ? WalkModel.Members.Length
            : m.Manifest.Api >= 71 ? WalkModel.Api71Members : WalkModel.PartyMembers;
    }
}
