// FFXU (lane B415, grant-spheres): mod API 29 — ffxu.data.item_name(id): the game's name of an item in the
// player's language, the lookup a grant's toast uses, for a mod's own labels. Read-only and not cheat-gated.
using System;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>Adds API 29 (<c>ffxu.data.item_name</c>) to an API 29+ mod's <c>ffxu.data</c> (built by
        /// <see cref="Api3"/>).</summary>
        private void Api29Data(Mod m, Table data)
        {
            data.Set("item_name", DynValue.NewCallback((c, a) => DataItemName(m, a), "item_name"));
        }

        /// <summary>The steps one <c>ffxu.data.item_name</c> read costs: one lookup in a table the game keeps
        /// parsed, so a mod's loop of reads still uses up the budget.</summary>
        public const long ItemNameReadSteps = 64;

        /// <summary><c>ffxu.data.item_name(id)</c>: the game's name of item <paramref name="id"/> in the player's
        /// language, as the toast of a grant shows it; or <c>nil, reason</c> while no game is loaded, for an item the
        /// game does not have, or when the host has no item names. <paramref name="id"/> is what
        /// <c>ffxu.cheats.grant_item</c> takes: <c>0x2000</c> + the kernel item table index, or a known sphere name.
        /// Not cheat-gated: it reads the game's text, nothing of the save.</summary>
        private DynValue DataItemName(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(ItemNameReadSteps);
            string reason = $"item must be 0x{GrantItemMin:x4}..0x{GrantItemMax:x4} or a known sphere name";
            var v = a[0];
            uint id;
            if (v.Type == DataType.Number)
            {
                double n = v.Number;
                if (n < GrantItemMin || n > GrantItemMax || Math.Floor(n) != n)
                    return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(reason));
                id = (uint)n;
            }
            else if (v.Type == DataType.String && KnownItemNames.TryGetValue(v.String.Trim(), out uint known))
                id = known;
            else
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(reason));
            string name = _services is IModItemCheats cheats ? cheats.ItemName(id) : null;
            if (string.IsNullOrEmpty(name))
                return DynValue.NewTuple(DynValue.Nil,
                    DynValue.NewString($"no name for item 0x{id:x4}: no game is loaded, or it has no such item"));
            return DynValue.NewString(Clip(name, MaxStringLength));
        }
    }
}
