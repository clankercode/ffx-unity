#nullable enable
using FFXU.Api;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>Triangle › Status (<c>MainMask</c> bit 6): the shown member's HP/MP, eight stats, AP, S.Lv, Overdrive.</summary>
    internal sealed class StatusPage : MemberPage
    {
        private static readonly string[] StatNames =
            { "Strength", "Defence", "Magic", "Magic def.", "Agility", "Luck", "Evasion", "Accuracy" };
        public override int Bit => 6;
        public override string Title => "Status";

        internal StatusPage(VisualElement safe, Ui? ui) : base(safe, ui) { }

        /// <summary>Lane B150: the member strip sits atop the page (a click switches member with the game's L1/R1).</summary>
        public override VisualElement? StripHost => Panel;

        internal override void BuildMember(Snapshot s, PartyMember m, IFieldMenuText text, FieldMenuRows rows)
        {
            rows.Values.Add($"HP {m.Hp}/{m.MaxHp}    MP {m.Mp}/{m.MaxMp}");
            for (int i = 0; i < StatNames.Length && i < m.Stats.Length; i++) rows.Values.Add($"{StatNames[i]}    {m.Stats[i]}");
            rows.Values.Add($"AP {m.Ap}    S.Lv {m.SphereLevels}    Overdrive {m.LimitCharge}/{m.LimitChargeMax}");
        }
    }
}
