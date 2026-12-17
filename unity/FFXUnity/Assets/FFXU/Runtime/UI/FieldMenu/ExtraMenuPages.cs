// FFXU (lane B196, aeon-tutorial): the story tutorial's own frame (slot 0x16), drawn from the game's state ("FXXM",
// ExtraMenusState). Lane B211 moved the Aeons (slot 7) and Customize (slot 9) sections to styled pages
// (AeonsPage.cs, CustomizePage.cs).
#nullable enable
using System;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.FieldMenu
{
    /// <summary>
    /// A plain page fed by the native extra menus record (<see cref="ExtraMenusState"/>): it reads the record once per
    /// render (no allocation once warm) and builds its rows from it. The checks set <see cref="State"/> directly.
    /// </summary>
    internal abstract class ExtraMenuPage : FieldMenuPage
    {
        private readonly byte[] _buffer = new byte[ExtraMenusState.WireBytes];
        private readonly byte[][] _labelBytes = new byte[ExtraMenusState.Labels][];
        private readonly string[] _labelText = new string[ExtraMenusState.Labels];
        private readonly byte[] _helpBytes = new byte[ExtraMenusState.HelpBytes];
        private byte[] _helpExact = Array.Empty<byte>();
        private int _helpLength = -1;
        private string _helpText = "";

        /// <summary>The newest record (cleared when the game reports none).</summary>
        internal readonly ExtraMenusState State = new();

        protected ExtraMenuPage(VisualElement safe, Ui? ui) : base(safe, ui)
        {
            for (int i = 0; i < ExtraMenusState.Labels; i++) { _labelBytes[i] = Array.Empty<byte>(); _labelText[i] = ""; }
        }

        /// <summary>For the tutorial check's cost line: renders and their summed Stopwatch ticks (main thread only).</summary>
        internal static int Renders;
        internal static long RenderTicks;
        internal static double RenderMs => RenderTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        public override void Render(Snapshot s, FfxGame? game, UiText text)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int n = game != null ? game.ExtraMenusState(_buffer) : 0;
            if (n <= 0 || !State.Parse(_buffer, n)) State.Clear();
            base.Render(s, game, text);
            RenderTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            Renders++;
        }

        /// <summary>Label <paramref name="i"/> decoded (cached until its bytes change), or <paramref name="fallback"/>.</summary>
        protected string Label(IFieldMenuText text, int i, string fallback)
        {
            if ((uint)i >= ExtraMenusState.Labels) return fallback;
            int len = State.LabelLength[i];
            if (len == 0) return fallback;
            var src = State.Label[i];
            var cached = _labelBytes[i];
            bool same = cached.Length == len;
            for (int k = 0; same && k < len; k++) same = cached[k] == src[k];
            if (!same)
            {
                cached = new byte[len];
                Buffer.BlockCopy(src, 0, cached, 0, len);
                _labelBytes[i] = cached;
                _labelText[i] = text.Raw(cached);
            }
            return _labelText[i].Length > 0 ? _labelText[i] : fallback;
        }

        /// <summary>The game's help line (cached until it changes), or "".</summary>
        protected string Help(IFieldMenuText text)
        {
            int len = State.HelpLength;
            bool same = len == _helpLength;
            for (int k = 0; same && k < len; k++) same = _helpBytes[k] == State.Help[k];
            if (same) return _helpText;
            _helpLength = len;
            Buffer.BlockCopy(State.Help, 0, _helpBytes, 0, len);
            if (len == 0) return _helpText = "";
            if (_helpExact.Length != len) _helpExact = new byte[len];
            Buffer.BlockCopy(State.Help, 0, _helpExact, 0, len);
            return _helpText = text.Raw(_helpExact);
        }

        /// <summary>The tutorial's line under the help, when the game's tutorial controller runs this section.</summary>
        protected static string WithTutorial(string help, bool tutorial) =>
            !tutorial ? help : Text.HintLine.Joined(help, TutorialPage.Hint);
    }

    /// <summary>
    /// The game's story tutorial controller (<c>MainMask</c> bit 0x16, <c>TkMenuCtrlTuto</c>) when no other page draws
    /// its step: a frame with the step's help line and how to skip, so no tutorial step is ever a blank screen. The
    /// Aeons, Customize and Sphere Grid steps draw their own pages above it (lane B196).
    /// </summary>
    internal sealed class TutorialPage : ExtraMenuPage
    {
        /// <summary>A hint template (lane B509): its keys are tokens, named for the player's device and drawn as badges.</summary>
        internal const string Hint = "Tutorial · Skip tutorial: [End], [L3] or the button";

        public override int Bit => ExtraMenusState.SlotTutorial;
        public override string Title => "Tutorial";

        internal TutorialPage(VisualElement safe, Ui? ui) : base(safe, ui) { }

        internal override void Build(Snapshot s, IFieldMenuText text, FieldMenuRows rows)
        {
            string help = Help(text);
            rows.Text = Text.HintLine.Joined(help, Hint);
        }
    }
}
