// FFXU (lane B168, anim-retarget): live numbers for the retarget's checks (spec 2026-12-07 §7, §8). Pure C#.
#nullable enable
using System;
using UnityEngine;

namespace FFXU.Runtime.Animation
{
    /// <summary>
    /// <c>--anim-report</c>: every second, a log line per retargeted character with
    /// <list type="bullet">
    /// <item>identity rigs: the largest angle and distance between a drawn bone and the game's element in the
    /// character's space (spec §7: under 0.05°);</item>
    /// <item>replacements: the foot slide (spec §8), the drawn foot's travel along the ground while the game's foot is
    /// planted, per planted second and against the drawn character's height.</item>
    /// </list>
    /// Off: nothing is measured.
    /// </summary>
    internal static class RetargetReport
    {
        public static bool On => _on ??= GameSettings.Flag("anim-report") || GameSettings.Arg("anim-report") != null;
        private static bool? _on;
        internal static void SetForTest(bool? on) => _on = on;

        /// <summary>A game foot moving slower than this (game units a second, along the ground) is planted.</summary>
        public const float PlantedSpeed = 2.5f;

        /// <summary>One foot's running numbers.</summary>
        internal struct Foot
        {
            public Vector3 LastGame, LastDrawn;
            public bool Seen;
            public double PlantedSeconds, Slide, GameTravel, DrawnTravel;

            /// <summary>Adds a frame: the game's foot and the drawn foot, both in the character's space.</summary>
            public void Add(Vector3 game, Vector3 drawn, float dt)
            {
                if (Seen && dt > 0f)
                {
                    var g = game - LastGame; g.y = 0;
                    var d = drawn - LastDrawn; d.y = 0;
                    GameTravel += g.magnitude; DrawnTravel += d.magnitude;
                    if (g.magnitude / dt < PlantedSpeed) { PlantedSeconds += dt; Slide += d.magnitude; }
                }
                LastGame = game; LastDrawn = drawn; Seen = true;
            }
        }

        /// <summary>The per-character numbers (on its <see cref="RetargetState"/>).</summary>
        internal sealed class Numbers
        {
            public Foot Left, Right;
            public float MaxAngle, MaxDistance, SumAngle;
            public int Bones, Frames;
            public float NextLog;

            public void Clear() { Left = default; Right = default; MaxAngle = MaxDistance = SumAngle = 0; Bones = Frames = 0; }

            /// <summary>Slide per planted second, in game units (both feet).</summary>
            public double SlidePerSecond =>
                Left.PlantedSeconds + Right.PlantedSeconds > 0
                    ? (Left.Slide + Right.Slide) / (Left.PlantedSeconds + Right.PlantedSeconds) : 0;
        }

        /// <summary>The angle in degrees and distance between two poses.</summary>
        public static (float Angle, float Distance) Error(Matrix4x4 drawn, Matrix4x4 game)
        {
            var a = drawn.rotation; var b = game.rotation;
            return (Quaternion.Angle(a, b), Vector3.Distance(drawn.GetColumn(3), game.GetColumn(3)));
        }

        public static string Line(string model, bool identity, Numbers n, float height)
        {
            if (identity)
                return FormattableString.Invariant(
                    $"ffx retarget report: {model} identity frames={n.Frames} bones={n.Bones} max={n.MaxAngle:F4}deg mean={(n.Bones > 0 ? n.SumAngle / n.Bones : 0):F4}deg maxDist={n.MaxDistance:F5}");
            double slide = n.SlidePerSecond;
            return FormattableString.Invariant(
                $"ffx retarget report: {model} standin frames={n.Frames} planted={n.Left.PlantedSeconds + n.Right.PlantedSeconds:F2}s slide={slide:F3}u/s ({(height > 0 ? slide / height * 100 : 0):F2}% height/s) gameTravel={n.Left.GameTravel + n.Right.GameTravel:F2} drawnTravel={n.Left.DrawnTravel + n.Right.DrawnTravel:F2}");
        }
    }
}
