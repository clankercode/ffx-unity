// FFXU (lane B618, mp-avatars-and-model-override): mod API 71: ffxu.field.override_leader_model(id[, outfit]) draws the
// leader as somebody else for as long as a mod wants it (a multiplayer room: as the other players see them), over what a
// walking-model mod chose with set_leader_model. That choice is kept, may change meanwhile, and is drawn again by itself
// when the override ends: with nil, or with the mod, however it stops (StopApi38). The rules are WalkModel's.
#nullable enable
using FFXU.Runtime;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>Adds API 71's call to the <c>ffxu.field</c> table before it is sealed.</summary>
        private void Api71Field(Mod m, Table field) =>
            field.Set("override_leader_model", DynValue.NewCallback((c, a) => OverrideLeaderModelCall(m, a), "override_leader_model"));

        /// <summary>
        /// <c>override_leader_model(id[, outfit])</c>: <c>true</c>, or <c>false, why</c> for an unknown member or outfit (what
        /// was drawn stays). <c>"tidus"</c> is the story's own leader, whoever was chosen; <c>nil</c> ends the override.
        /// </summary>
        private DynValue OverrideLeaderModelCall(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(4);
            string fn = FieldFn + ".override_leader_model";
            var (id, outfit) = LeaderArguments(a, fn);
            if (id == null) { WalkModel.ClearOverride(m.Id); return DynValue.True; }
            if (WalkModel.TryOverride(id, outfit, m.Id, m.Name, out string error, KnownMembers(m))) return DynValue.True;
            return DynValue.NewTuple(DynValue.False, DynValue.NewString($"{fn}: {error}"));
        }
    }
}
