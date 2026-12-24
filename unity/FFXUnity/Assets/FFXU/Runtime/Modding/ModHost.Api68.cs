// FFXU (lane mp-fiends-host): mod API 68: the ground a mod's fiends stand and walk on. ffxu.field.floor, floor_nearest and
// floor_step ask the room's walk mesh in the game's own coordinates (Field.WalkMeshFloor). Read-only and ungated: it is
// the room's shape, nothing of the game changes. The other half of this version, fiends for ffxu.field.figure, is with the
// figures (ModHost.Api60.cs).
#nullable enable
using System;
using FFXU.Runtime.Field;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>What the calls charge, about what they cost on the largest rooms' meshes; the nearest place also one a
        /// unit of its radius.</summary>
        public const int FloorSteps = 20, FloorNearestSteps = 100, FloorStepSteps = 100;
        /// <summary><c>floor_nearest</c>'s radius when the mod gives none.</summary>
        public const float FloorNearestRadius = 60f;
        private const string NoFloor = "no walkable floor there", NoStep = "the way leaves the walkable floor";

        /// <summary>Adds API 68's calls to the <c>ffxu.field</c> table before it is sealed.</summary>
        private void Api68Field(Mod m, Table field)
        {
            field.Set("floor", DynValue.NewCallback((c, a) => FloorCall(m, a), "floor"));
            field.Set("floor_nearest", DynValue.NewCallback((c, a) => FloorNearestCall(m, a), "floor_nearest"));
            field.Set("floor_step", DynValue.NewCallback((c, a) => FloorStepCall(m, a), "floor_step"));
        }

        /// <summary><c>floor(x, y, z)</c>: <c>y, true</c>, or <c>nil, false, why</c>.</summary>
        private static DynValue FloorCall(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(FloorSteps);
            string why = "";
            if (FloorPlace(a, "floor", out float x, out float y, out float z, ref why) && FieldFloor.Now(out why) is { } floor)
            {
                if (floor.TrySample(x, y, z, out float at, out _)) return DynValue.NewTuple(DynValue.NewNumber(at), DynValue.True);
                why = NoFloor;
            }
            return DynValue.NewTuple(DynValue.Nil, DynValue.False, DynValue.NewString(why));
        }

        /// <summary><c>floor_nearest(x, y, z [, max_radius])</c>: <c>x, y, z</c>, or <c>nil, why</c>.</summary>
        private static DynValue FloorNearestCall(Mod m, CallbackArguments a)
        {
            bool given = a.Count > 3 && !a[3].IsNil();
            double radius = given ? a.AsType(3, "floor_nearest", DataType.Number).Number : FloorNearestRadius;
            bool fits = radius >= 0 && radius <= WalkMeshFloor.MaxRadius;
            m.Budget.Charge(FloorNearestSteps + (fits ? (long)radius : 0));
            string why = "";
            if (!FloorPlace(a, "floor_nearest", out float x, out float y, out float z, ref why)) return NilWith(why);
            if (!fits) return NilWith("max_radius must be 0 to 200");
            if (FieldFloor.Now(out why) is not { } floor) return NilWith(why);
            return floor.TryNearest(x, y, z, (float)radius, out x, out y, out z) ? FloorAnswer(x, y, z) : NilWith(NoFloor);
        }

        /// <summary><c>floor_step(x, y, z, dx, dz)</c>: <c>x, y, z</c> after the step, or <c>nil, why</c>.</summary>
        private static DynValue FloorStepCall(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(FloorStepSteps);
            string why = "";
            bool place = FloorPlace(a, "floor_step", out float x, out float y, out float z, ref why);
            double dx = a.AsType(3, "floor_step", DataType.Number).Number, dz = a.AsType(4, "floor_step", DataType.Number).Number;
            if (!place) return NilWith(why);
            if (!(Math.Abs(dx) <= WalkMeshFloor.MaxStep && Math.Abs(dz) <= WalkMeshFloor.MaxStep)) return NilWith("dx and dz must be within 200");
            if (FieldFloor.Now(out why) is not { } floor) return NilWith(why);
            return floor.TryStep(x, y, z, (float)dx, (float)dz, out x, out y, out z) ? FloorAnswer(x, y, z) : NilWith(NoStep);
        }

        private static DynValue FloorAnswer(float x, float y, float z) =>
            DynValue.NewTuple(DynValue.NewNumber(x), DynValue.NewNumber(y), DynValue.NewNumber(z));

        /// <summary>The first three arguments as a place; anything but numbers is an error, a number that is no place a refusal.</summary>
        private static bool FloorPlace(CallbackArguments a, string fn, out float x, out float y, out float z, ref string why)
        {
            double px = a.AsType(0, fn, DataType.Number).Number, py = a.AsType(1, fn, DataType.Number).Number, pz = a.AsType(2, fn, DataType.Number).Number;
            x = (float)px; y = (float)py; z = (float)pz;
            const double most = WalkMeshFloor.MaxPosition;
            if (Math.Abs(px) <= most && Math.Abs(py) <= most && Math.Abs(pz) <= most) return true;
            why = "x, y and z must be within 100000";
            return false;
        }
    }
}
