// FFXU (lane B391, equip-marks): mod API version 22 — read-only equipment marks (ffxu.equip_marks).
using System;
using FFXU.Runtime.EquipmentMarks;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>
    /// API 22: optional override for supplying equipment marks to <c>ffxu.equip_marks</c> in tests.
    /// Kept apart from <see cref="IModServices"/> so existing test fakes compile unchanged.
    /// </summary>
    public interface IModEquipMarks
    {
        EquipmentMarksStore EquipMarks { get; }
    }

    public sealed partial class ModHost
    {
        private static readonly DynValue MarkSaleValue = DynValue.NewString("sale");
        private static readonly DynValue MarkFavValue = DynValue.NewString("favourite");

        public sealed partial class Mod
        {
            internal int EquipMarksCachedVersion = -1;
            internal EquipmentMarksStore EquipMarksCachedStore;
            internal DynValue EquipMarksAllValue;
            internal DynValue EquipMarksCountsValue;
        }

        private void Api22(Mod m, Table ffxu)
        {
            var tbl = new Table(m.Script);
            tbl.Set("get", DynValue.NewCallback((c, a) => EquipMarksGetCall(m, a), "get"));
            tbl.Set("all", DynValue.NewCallback((c, a) => EquipMarksAllCall(m), "all"));
            tbl.Set("counts", DynValue.NewCallback((c, a) => EquipMarksCountsCall(m), "counts"));
            if (m.Manifest.Api >= 33) Api33EquipMarks(m, tbl); // lane B449: set, remembered, remember, forget
            ffxu.Set("equip_marks", ReadOnly(m, tbl, "ffxu.equip_marks"));
        }

        private void StopApi22(Mod m)
        {
            m.EquipMarksCachedVersion = -1;
            m.EquipMarksCachedStore = null;
            m.EquipMarksAllValue = null;
            m.EquipMarksCountsValue = null;
            m.EquipRememberedValue = null;
            m.EquipRememberedStore = null;
            m.EquipRememberedVersion = -1;
        }

        private EquipmentMarksStore ActiveEquipMarks() =>
            (_services as IModEquipMarks)?.EquipMarks ?? EquipmentMarksStore.Current;

        private DynValue EquipMarksGetCall(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(4);
            if (a.Count < 1) throw new ScriptRuntimeException("ffxu.equip_marks.get: expected (slot)");
            var v = a[0];
            if (v.Type != DataType.Number || double.IsNaN(v.Number) || double.IsInfinity(v.Number))
                throw new ScriptRuntimeException("ffxu.equip_marks.get: slot must be an integer (0..199 or 0x5000..0x50c7)");
            int raw = (int)Math.Floor(v.Number);
            if (raw != v.Number)
                throw new ScriptRuntimeException("ffxu.equip_marks.get: slot must be an integer");
            var mark = ActiveEquipMarks().GetMarkBySlot(raw);
            return mark switch
            {
                EquipmentMark.ForSale => MarkSaleValue,
                EquipmentMark.Favourite => MarkFavValue,
                _ => DynValue.Nil,
            };
        }

        private void EnsureEquipMarksCache(Mod m)
        {
            var store = ActiveEquipMarks();
            if (ReferenceEquals(m.EquipMarksCachedStore, store) && m.EquipMarksCachedVersion == store.Version
                && m.EquipMarksAllValue != null && m.EquipMarksCountsValue != null)
                return;

            var script = m.Script;
            var entries = store.Entries;
            m.Budget.Charge(16 + entries.Count * 2);
            var all = new Table(script);
            int sale = 0, fav = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e.Mark == EquipmentMark.ForSale) sale++;
                else if (e.Mark == EquipmentMark.Favourite) fav++;
                else continue;

                var row = new Table(script);
                row.Set("slot", DynValue.NewNumber(e.Slot));
                row.Set("mark", e.Mark == EquipmentMark.ForSale ? MarkSaleValue : MarkFavValue);
                row.Set("name_id", DynValue.NewNumber(e.Fingerprint.NameId));
                row.Set("owner", DynValue.NewNumber(e.Fingerprint.OwnerChr));
                row.Set("is_armor", DynValue.NewBoolean(e.Fingerprint.IsArmor));
                row.Set("slots", DynValue.NewNumber(e.Fingerprint.Slots));

                var ab = new Table(script);
                int abIdx = 1;
                for (int k = 0; k < 4; k++)
                {
                    ushort id = e.Fingerprint.Ability(k);
                    if (id != GearFingerprint.EmptyAbility)
                        ab.Set(abIdx++, DynValue.NewNumber(id));
                }
                row.Set("abilities", ReadOnly(m, ab, "ffxu.equip_marks.abilities"));
                all.Set(sale + fav, ReadOnly(m, row, "ffxu.equip_marks.entry"));
            }

            var counts = new Table(script);
            counts.Set("sale", DynValue.NewNumber(sale));
            counts.Set("favourite", DynValue.NewNumber(fav));
            counts.Set("total", DynValue.NewNumber(sale + fav));

            m.EquipMarksAllValue = ReadOnly(m, all, "ffxu.equip_marks.all");
            m.EquipMarksCountsValue = ReadOnly(m, counts, "ffxu.equip_marks.counts");
            m.EquipMarksCachedStore = store;
            m.EquipMarksCachedVersion = store.Version;
        }

        private DynValue EquipMarksAllCall(Mod m)
        {
            m.Budget.Charge(4);
            EnsureEquipMarksCache(m);
            return m.EquipMarksAllValue;
        }

        private DynValue EquipMarksCountsCall(Mod m)
        {
            m.Budget.Charge(4);
            EnsureEquipMarksCache(m);
            return m.EquipMarksCountsValue;
        }
    }
}
