#nullable enable
using FFXU.Api;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>Triangle › Overdrive (<c>MainMask</c> bit 21): the shown member's charge and Overdrive mode.</summary>
    internal sealed class OverdrivePage : MemberPage
    {
        public override int Bit => 21;
        public override string Title => "Overdrive";

        internal OverdrivePage(VisualElement safe, Ui? ui) : base(safe, ui) { }

        internal override void BuildMember(Snapshot s, PartyMember m, IFieldMenuText text, FieldMenuRows rows) =>
            rows.Values.Add($"Charge {m.LimitCharge}/{m.LimitChargeMax}    Mode {m.OverdriveMode}");
    }
}
