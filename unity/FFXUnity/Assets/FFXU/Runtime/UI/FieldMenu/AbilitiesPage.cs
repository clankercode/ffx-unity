#nullable enable
using FFXU.Api;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>
    /// Triangle › Abilities (<c>MainMask</c> bit 2): the shown member's learnt commands (kernel <c>0x3000</c> on), then
    /// the party's shared ones (<c>0x3060</c> on), at most 12 rows.
    /// </summary>
    internal sealed class AbilitiesPage : MemberPage
    {
        internal const int MaxRows = 12;
        public override int Bit => 2;
        public override string Title => "Abilities";

        internal AbilitiesPage(VisualElement safe, Ui? ui) : base(safe, ui) { }

        internal override void BuildMember(Snapshot s, PartyMember m, IFieldMenuText text, FieldMenuRows rows)
        {
            AddCommands(text, rows, m.Commands, 0x3000, 96);
            AddCommands(text, rows, s.Save.SharedCommands, 0x3060, s.Save.SharedCommands.Length * 8);
        }

        private static void AddCommands(IFieldMenuText text, FieldMenuRows rows, byte[] bits, int start, int limit)
        {
            for (int i = 0; i < limit && i < bits.Length * 8 && rows.Values.Count < MaxRows; i++)
                if ((bits[i / 8] & (1 << (i % 8))) != 0) rows.Values.Add(text.Kernel(start + i));
        }
    }
}
