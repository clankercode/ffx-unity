// FFXU (lane B483, walk-model-mod): mod API version 38 — who the player walks as in the field. ffxu.field.leader_model()
// reads the choice and what the leader is drawn as now; ffxu.field.set_leader_model(id[, outfit]) chooses another party
// member (or one of their outfits) to draw on the field leader; the leader_changed event says when the drawn model
// changed. Drawing only: the game's leader, its scripts and saves never change (WalkModel).
#nullable enable
using FFXU.Runtime;
using FFXU.Runtime.Looks.ModelDetail;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        private const string FieldFn = "ffxu.field";

        public sealed partial class Mod
        {
            /// <summary>What <c>ffxu.field.leader_model()</c> last gave, with the revisions it was built at.</summary>
            internal DynValue? LeaderValue;
            internal int LeaderChoice = -1, LeaderShown = -1, LeaderCostumes = -1;
        }

        /// <summary>The walking model's <see cref="WalkModel.ShownRevision"/> the last <c>leader_changed</c> was fired at.</summary>
        private int _leaderShown = -1;

        /// <summary>Adds API 38's table to the <c>ffxu</c> of a mod at API 38 or newer.</summary>
        private void Api38(Mod m, Table ffxu)
        {
            // a mod sees changes from its load on, not the state it started in
            if (!Handles(ModEvent.LeaderChanged)) _leaderShown = WalkModel.ShownRevision;
            var field = new Table(m.Script);
            field.Set("leader_model", DynValue.NewCallback((c, a) => LeaderModelCall(m), "leader_model"));
            field.Set("set_leader_model", DynValue.NewCallback((c, a) => SetLeaderModelCall(m, a), "set_leader_model"));
            field.Set("members", DynValue.NewCallback((c, a) => LeaderMembersCall(m), "members"));
            if (m.Manifest.Api >= 59) Api59Field(m, field); // lane B599: actors
            if (m.Manifest.Api >= 60) Api60Field(m, field); // lane B600 (mp-figures)
            if (m.Manifest.Api >= 63) Api63Field(m, field); // lane B614: warp
            if (m.Manifest.Api >= 68) Api68Field(m, field); // lane mp-fiends-host: the walkable floor
            if (m.Manifest.Api >= 69) Api69Field(m, field); // lane mp-scene-actors
            if (m.Manifest.Api >= 71) Api71Field(m, field); // lane B618: the override
            ffxu.Set("field", ReadOnly(m, field, "ffxu.field"));
        }

        /// <summary>A stopped mod's choice goes with it: the story's leader is drawn again. So does its override (API 71).</summary>
        private void StopApi38(Mod m)
        {
            m.LeaderValue = null;
            WalkModel.ClearOverride(m.Id);
            if (WalkModel.Owner == m.Id) WalkModel.Reset();
        }

        /// <summary>
        /// A read-only <c>{ id, outfit, story_model, shown_model, status }</c>: the chosen member's id (<c>"tidus"</c>: no
        /// choice), the outfit id (<c>""</c>: their own clothes), the model the game asks for on the leader, the model drawn
        /// on it now, and why (<c>off</c>, <c>shown</c>, <c>loading</c>, <c>story</c>, <c>battle</c>, <c>no-rig</c>). Lane B618:
        /// <c>owner</c>, the mod that chose, <c>override</c>, what another mod has drawn instead
        /// (<c>{ id, outfit, owner, owner_name }</c>, nil without one), and <c>costumes</c>, those of Settings › Graphics. For
        /// every mod that has this call: FFXU may override the choice of any of them. Built once per change.
        /// </summary>
        private DynValue LeaderModelCall(Mod m)
        {
            m.Budget.Charge(2);
            if (m.LeaderValue != null && m.LeaderChoice == WalkModel.Revision && m.LeaderShown == WalkModel.ShownRevision
                && m.LeaderCostumes == ModelDetailSettings.Revision)
                return m.LeaderValue;
            var t = new Table(m.Script);
            t.Set("id", DynValue.NewString(WalkModel.ChosenMember));
            t.Set("outfit", DynValue.NewString(WalkModel.ChosenOutfit));
            t.Set("story_model", DynValue.NewString(WalkModel.StoryModel));
            t.Set("shown_model", DynValue.NewString(WalkModel.ShownModel));
            t.Set("status", DynValue.NewString(WalkModel.Status));
            if (WalkModel.Owner is { } owner) t.Set("owner", DynValue.NewString(owner));
            if (WalkModel.Overridden)
            {
                var top = WalkModel.TopOverride;
                var o = new Table(m.Script);
                o.Set("id", DynValue.NewString(top.Member));
                o.Set("outfit", DynValue.NewString(top.Outfit));
                o.Set("owner", DynValue.NewString(top.Owner));
                o.Set("owner_name", DynValue.NewString(top.OwnerName));
                t.Set("override", ReadOnly(m, o, FieldFn + ".leader_model.override"));
            }
            var costumes = new Table(m.Script);
            costumes.Set("yuna", DynValue.NewString(ModelDetailSettings.YunaOutfitPreference));
            costumes.Set("rikku", DynValue.NewString(ModelDetailSettings.RikkuOutfitPreference));
            t.Set("costumes", ReadOnly(m, costumes, FieldFn + ".leader_model.costumes"));
            m.LeaderValue = ReadOnly(m, t, FieldFn + ".leader_model");
            m.LeaderChoice = WalkModel.Revision;
            m.LeaderShown = WalkModel.ShownRevision;
            m.LeaderCostumes = ModelDetailSettings.Revision;
            return m.LeaderValue;
        }

        /// <summary>
        /// <c>set_leader_model(id[, outfit])</c>: <c>true</c>, or <c>false, why</c> for an unknown member or outfit (the
        /// last choice stays). <c>nil</c> or <c>"tidus"</c> puts the story's leader back.
        /// </summary>
        private DynValue SetLeaderModelCall(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(4);
            string fn = FieldFn + ".set_leader_model";
            var (id, outfit) = LeaderArguments(a, fn);
            if (WalkModel.TrySet(id, outfit, m.Id, out string error, partyOnly: m.Manifest.Api < 71)) return DynValue.True;
            return DynValue.NewTuple(DynValue.False, DynValue.NewString($"{fn}: {error}"));
        }

        /// <summary><c>(id[, outfit])</c>, each a text or nil.</summary>
        private static (string? Id, string? Outfit) LeaderArguments(CallbackArguments a, string fn)
        {
            string? Read(int at, string name)
            {
                var v = a.Count > at ? a[at] : DynValue.Nil;
                if (v.IsNil()) return null;
                return v.Type == DataType.String ? Clip(v.String, 32) : throw new ScriptRuntimeException($"{fn}: '{name}' must be a string or nil");
            }
            return (Read(0, "id"), Read(1, "outfit"));
        }

        /// <summary>
        /// Read-only rows <c>{ id, name, outfits = { { id, name, needs_x2 } } }</c> of the members a mod may choose,
        /// in the party's order (Tidus first: the story's leader). From API 71 on the people of the story come after them,
        /// and every row has the <c>model_id</c> the multiplayer mods know the character by.
        /// </summary>
        private DynValue LeaderMembersCall(Mod m)
        {
            m.Budget.Charge(8);
            var all = new Table(m.Script);
            bool people = m.Manifest.Api >= 71;
            for (int i = 0; i < (people ? WalkModel.Members.Length : WalkModel.PartyMembers); i++)
            {
                var member = WalkModel.Members[i];
                var row = new Table(m.Script);
                row.Set("id", DynValue.NewString(member.Id));
                row.Set("name", DynValue.NewString(member.Label));
                if (people) row.Set("model_id", DynValue.NewNumber(member.Key));
                var outfits = new Table(m.Script);
                int n = 0;
                for (int o = 0; o < WalkModel.Outfits.Length; o++)
                {
                    var outfit = WalkModel.Outfits[o];
                    if (outfit.Member != member.Id) continue;
                    var orow = new Table(m.Script);
                    orow.Set("id", DynValue.NewString(outfit.Id));
                    orow.Set("name", DynValue.NewString(outfit.Label));
                    orow.Set("needs_x2", DynValue.NewBoolean(outfit.NeedsX2));
                    outfits.Set(++n, ReadOnly(m, orow, FieldFn + ".members.outfit"));
                }
                row.Set("outfits", ReadOnly(m, outfits, FieldFn + ".members.outfits"));
                all.Set(i + 1, ReadOnly(m, row, FieldFn + ".members.row"));
            }
            return ReadOnly(m, all, FieldFn + ".members");
        }

        /// <summary>
        /// Lane B483, each frame: fires <c>leader_changed(shown_model, status)</c> when the drawn leader or (lane B618) who
        /// overrides it changed, only while some mod handles it.
        /// </summary>
        public void PollLeader()
        {
            if (!Handles(ModEvent.LeaderChanged)) { _leaderShown = WalkModel.ShownRevision; return; }
            int shown = WalkModel.ShownRevision;
            if (shown == _leaderShown) return;
            _leaderShown = shown;
            Fire(ModEvent.LeaderChanged, WalkModel.ShownModel, WalkModel.Status);
        }
    }
}
