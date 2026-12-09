// FFXU (lane B196, aeon-tutorial): the Triangle menu's Aeons (slot 7) and Customize (slot 9) sections, and the
// story tutorial's own frame (slot 0x16), drawn from the game's state ("FXXM", ExtraMenusState).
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
            !tutorial ? help : help.Length == 0 ? TutorialPage.Hint : help + "\n" + TutorialPage.Hint;
    }

    /// <summary>
    /// Triangle › Aeons (<c>MainMask</c> bit 7, <c>TkMenuCtrlSummon</c>): the aeon named, its three commands (Status,
    /// Growth, Stats) with the game's cursor, and the open sub-window: the growth list (each ability with the item it
    /// costs) or the ten stats. The aeon-skill tutorial after Belgemine runs this slot under slot 0x16.
    /// </summary>
    internal sealed class AeonsPage : ExtraMenuPage
    {
        internal static readonly string[] CommandFallback = { "Status", "Growth", "Stats" };
        internal static readonly string[] StatFallback =
            { "HP", "MP", "Strength", "Defense", "Magic", "Magic Def.", "Agility", "Luck", "Evasion", "Accuracy" };

        public override int Bit => ExtraMenusState.SlotAeons;
        public override string Title => "Aeons";

        internal AeonsPage(VisualElement safe, Ui? ui) : base(safe, ui) { }

        internal override void Build(Snapshot s, IFieldMenuText text, FieldMenuRows rows)
        {
            var st = State;
            if (st.Focus == ExtraMenusState.FocusAeonList)
            {
                int cmdIdx = st.Window[0].Present ? st.Window[0].Cursor : 0;
                if (st.CommandCount > 1 && (uint)cmdIdx < st.CommandCount)
                {
                    byte kind = st.CommandKinds[cmdIdx];
                    string cmd = Label(text, ExtraMenusState.LabelCommands + kind, kind < 3 ? CommandFallback[kind] : "");
                    if (cmd.Length > 0) rows.Title = $"{Title} / {cmd}";
                }
            }
            else if (st.Aeon != 0xff && st.Aeon < s.Save.Members.Count)
            {
                rows.Title = $"{Title} / {text.Member(s, st.Aeon)}";
            }
            rows.Text = WithTutorial(Help(text), st.Tutorial);
            if (!st.Open || st.Slot != ExtraMenusState.SlotAeons)
            {
                rows.Values.Add("…");
                return;
            }
            switch (st.Focus)
            {
                case ExtraMenusState.FocusAeonList:
                    for (int i = 0; i < st.RowCount; i++)
                    {
                        int id = st.Rows[i].Id;
                        if (id < s.Save.Members.Count)
                        {
                            var m = s.Save.Members[id];
                            rows.Values.Add($"{text.Member(s, id)}    HP {m.Hp}/{m.MaxHp}    MP {m.Mp}/{m.MaxMp}");
                        }
                        else
                        {
                            rows.Values.Add($"#{id}");
                        }
                    }
                    if (rows.Values.Count == 0) rows.Values.Add("—");
                    rows.Active = st.AeonCount > 0 ? st.AeonPos : -1;
                    break;
                case ExtraMenusState.FocusAeonGrowth:
                    rows.First = st.RowBase;
                    for (int i = 0; i < st.RowCount; i++)
                    {
                        var r = st.Rows[i];
                        if (r.Id == 0 || r.Kind == 0) continue;
                        string name = text.Kernel(r.Id);
                        string cost = r.HasItem ? $"    {text.Kernel(r.Item)} ×{r.Need}" : "";
                        string mark = r.Kind == ExtraMenusRow.GrowLearnt ? "  (learnt)" : "";
                        rows.Values.Add(name + mark + cost);
                        rows.Enabled.Add(r.Kind == ExtraMenusRow.GrowLearnable);
                    }
                    if (rows.Values.Count == 0) rows.Values.Add("—");
                    rows.Active = st.Cursor >= 0 ? st.Cursor - st.RowBase : -1;
                    break;
                case ExtraMenusState.FocusAeonStats:
                case ExtraMenusState.FocusAeonStatus:
                    AddStats(s, text, rows, st.Focus == ExtraMenusState.FocusAeonStats);
                    if (st.Focus == ExtraMenusState.FocusAeonStats) rows.Active = st.Cursor;
                    break;
                default:
                    for (int k = 0; k < st.CommandCount; k++)
                    {
                        byte kind = st.CommandKinds[k];
                        rows.Values.Add(Label(text, ExtraMenusState.LabelCommands + kind, kind < 3 ? CommandFallback[kind] : "?"));
                    }
                    rows.Active = st.Window[0].Present ? st.Window[0].Cursor : -1;
                    break;
            }
        }

        private void AddStats(Snapshot s, IFieldMenuText text, FieldMenuRows rows, bool selectable)
        {
            var st = State;
            PartyMember? m = st.Aeon < s.Save.Members.Count ? s.Save.Members[st.Aeon] : null;
            for (int k = 0; k < ExtraMenusState.Stats; k++)
            {
                string name = Label(text, ExtraMenusState.LabelStats + k, StatFallback[k]);
                string value = m == null ? "" : k == 0 ? $"{m.Hp}/{m.MaxHp}" : k == 1 ? $"{m.Mp}/{m.MaxMp}"
                    : k - 2 < m.Stats.Length ? m.Stats[k - 2].ToString() : "";
                rows.Values.Add($"{name}    {value}");
                if (selectable) rows.Enabled.Add((st.GrowMask & (1u << k)) != 0);
            }
        }
    }

    /// <summary>
    /// Triangle › Customize (<c>MainMask</c> bit 9, <c>TkMenuCtrlKaizou</c>): the gear list, then the abilities a piece
    /// can take with the item each costs. The Customize tutorial (Guadosalam) runs this slot under slot 0x16.
    /// </summary>
    internal sealed class CustomizePage : ExtraMenuPage
    {
        private readonly GearSpoil[] _gear = new GearSpoil[ExtraMenusState.MaxRows];

        public override int Bit => ExtraMenusState.SlotCustomize;
        public override string Title => "Customize";

        internal CustomizePage(VisualElement safe, Ui? ui) : base(safe, ui)
        {
            for (int i = 0; i < _gear.Length; i++) _gear[i] = new GearSpoil { Used = true };
        }

        internal override void Build(Snapshot s, IFieldMenuText text, FieldMenuRows rows)
        {
            var st = State;
            rows.Text = WithTutorial(Help(text), st.Tutorial);
            if (!st.Open || st.Slot != ExtraMenusState.SlotCustomize)
            {
                rows.Values.Add("…");
                return;
            }
            rows.First = st.RowBase;
            for (int i = 0; i < st.RowCount; i++)
            {
                var r = st.Rows[i];
                if (st.Focus == ExtraMenusState.FocusCustomizeList)
                {
                    if (r.Id == 0 || r.Kind == 0 || r.Kind == 0x11) continue;
                    string cost = r.HasItem ? $"    {text.Kernel(r.Item)} ×{r.Need}" : "";
                    rows.Values.Add(text.Kernel(r.Id) + cost);
                    rows.Enabled.Add(r.Kind == ExtraMenusRow.KaizouUsable);
                }
                else
                {
                    if (r.IsGear)
                    {
                        var g = _gear[i];
                        g.NameId = r.GearName; g.Character = r.GearCharacter; g.Kana = r.GearKana != 0;
                        rows.Values.Add(text.Gear(g));
                    }
                    else rows.Values.Add("");
                    rows.Enabled.Add(r.IsGear);
                }
            }
            if (rows.Values.Count == 0) rows.Values.Add("—");
            rows.Active = st.Cursor >= 0 ? st.Cursor - st.RowBase : -1;
        }
    }

    /// <summary>
    /// The game's story tutorial controller (<c>MainMask</c> bit 0x16, <c>TkMenuCtrlTuto</c>) when no other page draws
    /// its step: a frame with the step's help line and how to skip, so no tutorial step is ever a blank screen. The
    /// Aeons, Customize and Sphere Grid steps draw their own pages above it (lane B196).
    /// </summary>
    internal sealed class TutorialPage : ExtraMenuPage
    {
        internal const string Hint = "Tutorial · Skip tutorial: End, L3 or the button";

        public override int Bit => ExtraMenusState.SlotTutorial;
        public override string Title => "Tutorial";

        internal TutorialPage(VisualElement safe, Ui? ui) : base(safe, ui) { }

        internal override void Build(Snapshot s, IFieldMenuText text, FieldMenuRows rows)
        {
            string help = Help(text);
            rows.Text = help.Length == 0 ? Hint : help + "\n" + Hint;
        }
    }
}
