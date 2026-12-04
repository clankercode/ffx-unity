#nullable enable
using FFXU.Api;
using FFXU.Interop;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle.Overdrive
{
    /// <summary>
    /// The Overdrive mini-games' screens (lane B28), owned by the battle HUD: the game's window of each decoded update
    /// read once (<see cref="OverdriveWindow"/>), and the screen of the one that runs drawn from it. The game reads the
    /// presses at its own frame and applies the result; nothing here writes to it.
    /// </summary>
    internal sealed class OverdriveScreens
    {
        private readonly byte[] _bytes = new byte[OverdriveWindow.Bytes];
        internal readonly OverdriveWindow Window = new();
        internal readonly SwordplayView Swordplay;
        internal static OverdriveScreens? Current { get; private set; }
        /// <summary>For the cost check: the time of this code (render and place).</summary>
        internal static bool Measure;
        internal static long Ticks;

        internal OverdriveScreens(VisualElement parent)
        {
            Swordplay = new SwordplayView(parent, GameSettings.ForceClassic);
            Current = this;
        }

        internal void Render(FfxGame? game, Snapshot s)
        {
            long t = Measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            int n = game == null || !s.World.Battle ? 0 : game.BattleOverdrive(_bytes);
            if (n < OverdriveWindow.Bytes || !Window.Parse(_bytes, n)) Window.Close();
            Swordplay.Render(Window);
            if (Measure) Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - t;
        }

        internal void Place(float alpha)
        {
            long t = Measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            Swordplay.Place(alpha);
            if (Measure) Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - t;
        }
    }
}
