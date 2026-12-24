// FFXU (lane ui-api66-wire): mod API 66: what the host adds to ffxu for the new window API: the question (ffxu.ui.confirm) and
// the clipboard (ffxu.clipboard.set). A window's spec at this API is read in ModHost.Api66.Window.cs.
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>The first mod API with the whole-spec check, the ask rule, the new kinds, the question and the clipboard.</summary>
        internal const int UiApi = 66;

        public sealed partial class Mod
        {
            /// <summary>API 66: what this mod was told about once (unknown fields, picks that are not there, cut rows).</summary>
            internal ModUiUnknownFields Unknown;
        }

        /// <summary>Whether the Lua that runs now is a handler the player caused: <see cref="Ask"/> says so for every call.</summary>
        internal readonly ModPlayerHandler Player = new ModPlayerHandler();
        /// <summary>The one question box. The runtime puts it on the screen and ticks it (<c>ModRuntime.TickQuestion</c>).</summary>
        internal readonly ModUiConfirm Question;
        /// <summary>Where a copy goes; the tests put one here that writes into a list.</summary>
        internal ModClipboardGate Clipboard;
        /// <summary>One for all mods: a check ends before any Lua runs.</summary>
        private readonly ModUiSpecCheck _check = new ModUiSpecCheck();

        /// <summary>A running mod may ask a question.</summary>
        internal bool RunsApi66
        {
            get
            {
                for (int i = 0; i < _mods.Count; i++) if (_mods[i].Running && _mods[i].Manifest.Api >= UiApi) return true;
                return false;
            }
        }

        private void Api66(Mod m, Table ffxu, Table ui)
        {
            m.Unknown = new ModUiUnknownFields(line => _services.Log(m.Id, line, true));
            m.Format = m.Script.Globals.Get("string").Table.Get("format");
            m.Try = m.Script.Call(m.Script.LoadString("local pcall = pcall return function(build) return pcall(build) end", null, "ffxu/build"));
            m.RefusedPicture = file =>
            {
                // one found good is not opened again for each redraw; the view reads an edited file by itself
                if (m.Pictures.ContainsKey(file)) return null;
                string refused = ImageRefused(m, file, out string path);
                if (refused == null) m.Pictures[file] = path;
                return refused;
            };
            ui.Set("confirm", DynValue.NewCallback((c, a) =>
            {
                UiCall(m, "confirm");
                return Question.Call(m.Id, m.Name, a, CheckFor(m), m.Unknown);
            }, "confirm"));
            var clipboard = new Table(m.Script);
            clipboard.Set("set", DynValue.NewCallback((c, a) => Clipboard.Call(m.Id, a, m.Budget), "set"));
            ffxu.Set("clipboard", ReadOnly(m, clipboard, "ffxu.clipboard"));
        }

        private ModUiSpecCheck CheckFor(Mod m)
        {
            _check.Budget = m.Budget;
            _check.ImageRefused = m.RefusedPicture;
            return _check;
        }

        /// <summary>The mod stopped, was switched off or is loaded again: its question goes with it, unanswered.</summary>
        private void StopApi66(Mod m)
        {
            Question.ModStopped(m.Id);
            m.Unknown = null;
            m.RefusedPicture = null;
            m.Pictures.Clear();
            m.Format = null;
            m.Try = null;
        }

        /// <summary>The player answered: <c>on_ok()</c> or <c>on_cancel()</c>, under the event budget.</summary>
        private void RunAnswer(string modId, DynValue fn, string what)
        {
            var m = Find(modId);
            if (m == null || !m.Running) return;
            PlayerActs(m);
            PushState(m);
            InvokeByPlayer(m, fn, m.Args0, what);
        }
    }
}
