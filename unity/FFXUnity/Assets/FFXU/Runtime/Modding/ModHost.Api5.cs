// FFXU (lane B161, fire-fixes): mod API version 5: ffxu.fire (read live Remastered fire state and
// safely tune brightness, warmth, and battle weapon fire, automatically reset when the mod unloads).
// Lane B178: blade_fire / gear_fire choose Remastered flames or the game's own sprites per kind of burning gear.
// Lane B253: blade_style picks how a blade burns: "sheet" (one fire along the blade) or "plumes" (B178's row).
using System;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>Live Remastered fire state handed to API 5 mods (<c>ffxu.fire.state()</c>).</summary>
    public readonly struct ModFireState
    {
        public readonly bool Enabled;
        public readonly bool WeaponFire;
        public readonly int Active;
        public readonly int WeaponActive;
        public readonly float Brightness;
        public readonly float Warmth;
        /// <summary>Lane B178: battle blades and compact gear burn Remastered (false: the game's own sprites).</summary>
        public readonly bool BladeFire;
        public readonly bool GearFire;
        /// <summary>Lane B253: how a blade burns, "sheet" or "plumes".</summary>
        public readonly string BladeStyle;

        public ModFireState(bool enabled, bool weaponFire, int active, int weaponActive, float brightness, float warmth,
            bool bladeFire = true, bool gearFire = true, string bladeStyle = "sheet")
        {
            BladeStyle = bladeStyle ?? "sheet";
            BladeFire = bladeFire;
            GearFire = gearFire;
            Enabled = enabled;
            WeaponFire = weaponFire;
            Active = active;
            WeaponActive = weaponActive;
            Brightness = brightness;
            Warmth = warmth;
        }
    }

    public sealed partial class ModHost
    {
        public sealed partial class Mod
        {
            internal bool HasFireTuning;
        }

        /// <summary>Adds API 5 (<c>ffxu.fire</c>) to an API 5+ mod's sandbox before <c>ffxu</c> is locked.</summary>
        private void Api5(Mod m, Table ffxu)
        {
            var fire = new Table(m.Script);
            fire.Set("state", DynValue.NewCallback((c, a) => FireState(m), "state"));
            fire.Set("tune", DynValue.NewCallback((c, a) => FireTune(m, a), "tune"));
            fire.Set("reset", DynValue.NewCallback((c, a) => FireReset(m), "reset"));
            ffxu.Set("fire", ReadOnly(m, fire, "ffxu.fire"));
        }

        private void StopApi5(Mod m)
        {
            if (m.HasFireTuning)
            {
                _services.ClearFireTuning(m.Id);
                m.HasFireTuning = false;
            }
        }

        private DynValue FireState(Mod m)
        {
            var s = _services.ReadFireState();
            var t = new Table(m.Script);
            t.Set("enabled", DynValue.NewBoolean(s.Enabled));
            t.Set("weapon_fire", DynValue.NewBoolean(s.WeaponFire));
            t.Set("active", DynValue.NewNumber(s.Active));
            t.Set("weapon_active", DynValue.NewNumber(s.WeaponActive));
            t.Set("brightness", DynValue.NewNumber(s.Brightness));
            t.Set("warmth", DynValue.NewNumber(s.Warmth));
            t.Set("blade_fire", DynValue.NewBoolean(s.BladeFire));
            t.Set("gear_fire", DynValue.NewBoolean(s.GearFire));
            t.Set("blade_style", DynValue.NewString(s.BladeStyle));
            return ReadOnly(m, t, "ffxu.fire.state");
        }

        private DynValue FireTune(Mod m, CallbackArguments a)
        {
            if (a.Count < 1 || a[0].Type != DataType.Table)
                return DynValue.NewTuple(DynValue.False, DynValue.NewString("options must be a table"));

            float? brightness = null;
            float? warmth = null;
            bool? weaponFire = null, bladeFire = null, gearFire = null;
            string bladeStyle = null;
            foreach (var pair in a[0].Table.Pairs)
            {
                if (pair.Key.Type != DataType.String)
                    return DynValue.NewTuple(DynValue.False, DynValue.NewString("option keys must be strings"));
                string key = pair.Key.String;
                var val = pair.Value;
                switch (key)
                {
                    case "brightness":
                        if (val.Type != DataType.Number || double.IsNaN(val.Number) || double.IsInfinity(val.Number)
                            || val.Number < 0.5 || val.Number > 1.5)
                            return DynValue.NewTuple(DynValue.False, DynValue.NewString("brightness must be a number in 0.5..1.5"));
                        brightness = (float)val.Number;
                        break;
                    case "warmth":
                        if (val.Type != DataType.Number || double.IsNaN(val.Number) || double.IsInfinity(val.Number)
                            || val.Number < 0.75 || val.Number > 1.25)
                            return DynValue.NewTuple(DynValue.False, DynValue.NewString("warmth must be a number in 0.75..1.25"));
                        warmth = (float)val.Number;
                        break;
                    case "weapon_fire":
                        if (val.Type != DataType.Boolean)
                            return DynValue.NewTuple(DynValue.False, DynValue.NewString("weapon_fire must be true or false"));
                        weaponFire = val.Boolean;
                        break;
                    case "blade_fire":
                    case "gear_fire":
                        if (val.Type != DataType.Boolean)
                            return DynValue.NewTuple(DynValue.False, DynValue.NewString(key + " must be true or false"));
                        if (key == "blade_fire") bladeFire = val.Boolean; else gearFire = val.Boolean;
                        break;
                    case "blade_style":
                        if (val.Type != DataType.String || (val.String != "sheet" && val.String != "plumes"))
                            return DynValue.NewTuple(DynValue.False, DynValue.NewString("blade_style must be \"sheet\" or \"plumes\""));
                        bladeStyle = val.String;
                        break;
                    default:
                        return DynValue.NewTuple(DynValue.False, DynValue.NewString($"unknown fire option '{key}'"));
                }
            }
            string error = _services.SetFireTuning(m.Id, brightness, warmth, weaponFire, bladeFire, gearFire, bladeStyle);
            if (error != null)
                return DynValue.NewTuple(DynValue.False, DynValue.NewString(error));
            m.HasFireTuning = true;
            return DynValue.True;
        }

        private DynValue FireReset(Mod m)
        {
            _services.ClearFireTuning(m.Id);
            m.HasFireTuning = false;
            return DynValue.True;
        }
    }
}
