// FFXU (lane B449, auto-sale-marks): mod API version 33 — equipment marks a mod can set, the remembered list,
// and the equip_mark_changed event.
using System;
using FFXU.Runtime.EquipmentMarks;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>
    /// API 33: the piece of gear in a <c>g_Equipment</c> slot, for <c>ffxu.equip_marks.set</c>. Kept apart from
    /// <see cref="IModServices"/> so existing test fakes compile unchanged; without it <c>set</c> refuses.
    /// </summary>
    public interface IModEquipGear
    {
        /// <summary>The piece in slot <c>0..199</c> as the Equipment page names it; false while none is known.</summary>
        bool TryGetGear(int slot, out GearIdentity gear);
    }

    public sealed partial class ModHost
    {
        public sealed partial class Mod
        {
            internal EquipmentMarksStore EquipRememberedStore;
            internal int EquipRememberedVersion = -1;
            internal DynValue EquipRememberedValue;
        }

        /// <summary>
        /// Adds API 33's calls to the API 22 <c>ffxu.equip_marks</c> table of a mod at API 33 or newer. Each mod has
        /// its own table, so a mod at API 32 or lower never sees them.
        /// </summary>
        private void Api33EquipMarks(Mod m, Table tbl)
        {
            tbl.Set("set", DynValue.NewCallback((c, a) => EquipMarksSetCall(m, a), "set"));
            tbl.Set("remembered", DynValue.NewCallback((c, a) => EquipRememberedCall(m), "remembered"));
            tbl.Set("remember", DynValue.NewCallback((c, a) => EquipRememberCall(m, a, true), "remember"));
            tbl.Set("forget", DynValue.NewCallback((c, a) => EquipRememberCall(m, a, false), "forget"));
        }

        private DynValue EquipMarksSetCall(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(8);
            if (a.Count < 2) throw new ScriptRuntimeException("ffxu.equip_marks.set: expected (slot, mark)");
            var v = a[0];
            if (v.Type != DataType.Number || double.IsNaN(v.Number) || double.IsInfinity(v.Number))
                throw new ScriptRuntimeException("ffxu.equip_marks.set: slot must be an integer (0..199 or 0x5000..0x50c7)");
            int raw = (int)Math.Floor(v.Number);
            if (raw != v.Number)
                throw new ScriptRuntimeException("ffxu.equip_marks.set: slot must be an integer");
            string name = a.AsType(1, "set", DataType.String).String;
            EquipmentMark mark;
            if (name == "sale") mark = EquipmentMark.ForSale;
            else if (name == "favourite") mark = EquipmentMark.Favourite;
            else if (name == "none") mark = EquipmentMark.None;
            else throw new ScriptRuntimeException($"ffxu.equip_marks.set: mark must be \"sale\", \"favourite\" or \"none\", not '{name}'");

            int slot = GearIdentity.NormalizeSlot(raw);
            if ((uint)slot >= GearIdentity.MaxSlots)
                throw new ScriptRuntimeException($"ffxu.equip_marks.set: no slot {raw} (0..199 or 0x5000..0x50c7)");
            var lookup = _services as IModEquipGear;
            if (lookup == null || !lookup.TryGetGear(slot, out var gear) || !gear.Valid)
                throw new ScriptRuntimeException($"ffxu.equip_marks.set: slot {slot} holds no gear known to the game, or no save is loaded");
            var marks = ActiveEquipMarks();
            // lane B611: the gear on the screen is another player's then (docs/multiplayer-save-borrow.md)
            if (marks.Held) return Answer(BattleSharing);
            marks.SetMark(in gear, mark, EquipmentMarkReason.Mod);
            return DynValue.NewString(name);
        }

        private DynValue EquipRememberedCall(Mod m)
        {
            m.Budget.Charge(8);
            var store = ActiveEquipMarks();
            if (ReferenceEquals(m.EquipRememberedStore, store) && m.EquipRememberedVersion == store.Version
                && m.EquipRememberedValue != null)
                return m.EquipRememberedValue;

            var list = store.Remembered;
            m.Budget.Charge(8 + list.Count * 4);
            var all = new Table(m.Script);
            for (int i = 0; i < list.Count; i++)
            {
                var f = list[i];
                var row = new Table(m.Script);
                row.Set("name_id", DynValue.NewNumber(f.NameId));
                row.Set("owner", DynValue.NewNumber(f.OwnerChr));
                row.Set("is_armor", DynValue.NewBoolean(f.IsArmor));
                row.Set("slots", DynValue.NewNumber(f.Slots));
                row.Set("abilities", AbilityArray(m, in f));
                all.Set(i + 1, ReadOnly(m, row, "ffxu.equip_marks.remembered.entry"));
            }
            m.EquipRememberedValue = ReadOnly(m, all, "ffxu.equip_marks.remembered");
            m.EquipRememberedStore = store;
            m.EquipRememberedVersion = store.Version;
            return m.EquipRememberedValue;
        }

        private DynValue EquipRememberCall(Mod m, CallbackArguments a, bool add)
        {
            m.Budget.Charge(16);
            string what = add ? "remember" : "forget";
            var t = Behind(a.AsType(0, what, DataType.Table).Table);
            var nameId = t.Get("name_id");
            var owner = t.Get("owner");
            if (nameId.Type != DataType.Number || owner.Type != DataType.Number)
                throw new ScriptRuntimeException($"ffxu.equip_marks.{what}: expected a table with name_id and owner numbers (as remembered() and all() give)");
            int id = (int)Math.Floor(nameId.Number), who = (int)Math.Floor(owner.Number);
            if (id != nameId.Number || who != owner.Number || id <= 0 || id > 0xffff || who < 0 || who > 0xff)
                throw new ScriptRuntimeException($"ffxu.equip_marks.{what}: name_id must be 1..65535 and owner 0..255");
            int slots = 0;
            var sv = t.Get("slots");
            if (sv.Type == DataType.Number) slots = (int)Math.Clamp(Math.Floor(sv.Number), 0, 4);
            var abilities = new int[4];
            var av = t.Get("abilities");
            if (av.Type == DataType.Table)
            {
                var arr = Behind(av.Table);
                for (int k = 1; k <= 4; k++) abilities[k - 1] = arr.Get(k).Type == DataType.Number ? (int)Math.Floor(arr.Get(k).Number) : 0;
            }
            var fp = new GearFingerprint((ushort)id, (byte)who, t.Get("is_armor").Boolean, (byte)slots,
                (ushort)Math.Clamp(abilities[0], 0, 0xffff), (ushort)Math.Clamp(abilities[1], 0, 0xffff),
                (ushort)Math.Clamp(abilities[2], 0, 0xffff), (ushort)Math.Clamp(abilities[3], 0, 0xffff));
            bool changed = add ? ActiveEquipMarks().Remember(in fp) : ActiveEquipMarks().Forget(in fp);
            return DynValue.NewBoolean(changed);
        }

        /// <summary>
        /// The table a read-only view reads through to (the table itself when it is none): what <c>remembered()</c> and
        /// <c>all()</c> give, so a mod can pass their entries straight to <c>remember</c> and <c>forget</c>.
        /// </summary>
        private static Table Behind(Table t) =>
            t.MetaTable?.Get("__index") is { Type: DataType.Table } behind ? behind.Table : t;

        /// <summary>The abilities of a fingerprint as API 22's entries list them: the non-empty ids, read-only.</summary>
        private DynValue AbilityArray(Mod m, in GearFingerprint f)
        {
            var ab = new Table(m.Script);
            int n = 1;
            for (int k = 0; k < 4; k++)
            {
                ushort id = f.Ability(k);
                if (id != GearFingerprint.EmptyAbility) ab.Set(n++, DynValue.NewNumber(id));
            }
            return ReadOnly(m, ab, "ffxu.equip_marks.abilities");
        }

        /// <summary>
        /// Raises <see cref="ModEvent.EquipMarkChanged"/> for each mark set since the last call. The count is read
        /// once, and each change is taken before its handler runs: a mark set inside a handler waits for the next
        /// call, so a handler that answers every event with a mark makes one event a frame, and no mark is lost
        /// when the batch is dropped. With no mod handling the event the queue is still drained.
        /// </summary>
        public void FirePendingEquipMarks(EquipmentMarksStore store)
        {
            int n = store.ChangeCount;
            bool handled = Handles(ModEvent.EquipMarkChanged);
            for (int i = 0; i < n && store.TakeChange(out var c); i++)
            {
                if (handled) FireEquipMarkChanged(c.Slot, c.Mark, c.Reason);
            }
        }

        /// <summary>Fires API 33 <c>equip_mark_changed(ev)</c> to every running API &gt;= 33 mod handling it.</summary>
        public void FireEquipMarkChanged(int slot, EquipmentMark mark, EquipmentMarkReason reason)
        {
            int index = (int)ModEvent.EquipMarkChanged;
            for (int i = 0; i < _mods.Count; i++)
            {
                var m = _mods[i];
                var list = m.Handlers[index];
                if (!m.Running || m.Manifest.Api < 33 || list == null || list.Count == 0) continue;
                PushState(m);
                var ev = new Table(m.Script);
                ev.Set("slot", DynValue.NewNumber(slot));
                ev.Set("mark", mark == EquipmentMark.ForSale ? MarkSaleValue
                    : mark == EquipmentMark.Favourite ? MarkFavValue : DynValue.NewString(""));
                ev.Set("reason", DynValue.NewString(EquipmentMarkText.ReasonName(reason)));
                m.Args1[0] = ReadOnly(m, ev, "equip_mark_changed");
                int n = list.Count;
                bool emptied = false; // a slot ffxu.off emptied before this dispatch (from any event's handler)
                for (int h = 0; h < n && m.Running; h++)
                    if (list[h] is { } fn) Invoke(m, fn, m.Args1, EventBudgetMs, "equip_mark_changed");
                    else emptied = true;
                DropEmptied(m, list, emptied);
            }
        }
    }
}
