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
        internal readonly BushidoView Bushido;
        internal readonly FuryView Fury;
        internal readonly SlotsView Slots;
        internal static OverdriveScreens? Current { get; private set; }
        /// <summary>For the cost check: the time of this code (render and place).</summary>
        internal static bool Measure;
        internal static long Ticks;

        internal OverdriveScreens(VisualElement parent)
        {
            bool classic = Looks.LiveLook.Classic;
            Swordplay = new SwordplayView(parent, classic);
            Bushido = new BushidoView(parent, classic);
            Fury = new FuryView(parent, classic);
            Slots = new SlotsView(parent, classic);
            Current = this;
        }

        private int _lookRevision = Looks.LiveLook.Revision;

        internal void Render(FfxGame? game, Snapshot s)
        {
            if (s.World.Battle && _lookRevision != Looks.LiveLook.Revision)
            {
                // lane B67/B75: F7 while in battle (skip hidden field repaints)
                _lookRevision = Looks.LiveLook.Revision;
                bool classic = Looks.LiveLook.Classic;
                Swordplay.SetClassic(classic); Bushido.SetClassic(classic); Fury.SetClassic(classic); Slots.SetClassic(classic);
            }
            long t = Measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            int n = game == null || !s.World.Battle ? 0 : game.BattleOverdrive(_bytes);
            if (n < OverdriveWindow.Bytes || !Window.Parse(_bytes, n)) Window.Close();
            Swordplay.Render(Window);
            Bushido.Render(Window);
            Fury.Render(Window);
            Slots.Render(Window);
            if (Measure) Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - t;
        }

        /// <summary>Whether any screen shows now (for the cost check).</summary>
        internal bool Showing => Swordplay.Visible || Bushido.Visible || Fury.Visible || Slots.Visible;

        internal void Place(float alpha)
        {
            long t = Measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            Swordplay.Place(alpha);
            Slots.Place(alpha);
            if (Measure) Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - t;
        }

        internal void Dispose()
        {
            Slots.Dispose();
            if (Current == this) Current = null;
        }
    }
}
