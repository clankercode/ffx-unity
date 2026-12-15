// FFXU (API 26, lane B415 grant-spheres): the cheats = true option of ffxu.menu.section (a section whose rows are
// cheats: Esc › Mods keeps it collapsed and greyed while "Allow cheat mods" is off) and ffxu.data.item_name (the
// game's name of an item, as the toast of a grant shows it).
using System;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>Adds API 26's read to an API 26+ mod's <c>ffxu.data</c> (built by <see cref="Api3"/>).</summary>
        private void Api26Data(Mod m, Table data)
        {
            data.Set("item_name", DynValue.NewCallback((c, a) => DataItemName(m, a), "item_name"));
        }

        /// <summary>Reads the API 26 option <c>opts.cheats</c> of <c>ffxu.menu.section</c>: true when the section's
        /// rows are cheats (<see cref="ModMenuSection.RequiresCheats"/>). Called for API 26+ mods only: below it the
        /// key is not read, so a mod written before the option existed keeps its sections as they were.</summary>
        private static bool SectionCheatsOption(Table opts)
        {
            var ch = opts.Get("cheats");
            if (ch.IsNil()) return false;
            if (ch.Type != DataType.Boolean)
                throw new ScriptRuntimeException("ffxu.menu.section: opts.cheats must be a boolean");
            return ch.Boolean;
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
