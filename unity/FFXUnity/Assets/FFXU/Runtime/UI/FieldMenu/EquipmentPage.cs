#nullable enable
using FFXU.Api;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>Triangle › Equipment (<c>MainMask</c> bit 4): the shown member's weapon and armour.</summary>
    internal sealed class EquipmentPage : MemberPage
    {
        public override int Bit => 4;
        public override string Title => "Equipment";

        internal EquipmentPage(VisualElement safe, Ui? ui) : base(safe, ui) { }

        internal override void BuildMember(Snapshot s, PartyMember m, IFieldMenuText text, FieldMenuRows rows)
        {
            rows.Values.Add($"Weapon  {text.Gear(m.WeaponGear)}");
            rows.Values.Add($"Armour  #{m.Armour}");
        }
    }
}
