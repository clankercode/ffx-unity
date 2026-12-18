// FFXU (lane B544, autobattle-editor-followups): the host's toast for a mod it stopped, said where nothing covers it.
#nullable enable
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The toast the host makes when it stops a mod (for its budget, or for an error), said where nothing covers it.
    /// Its row in the pickup feed is covered in a battle and under the game's menus, and a stopped mod's windows go
    /// with it: the player saw them vanish and nothing else (lane B464's review). One box, the look toast's shape,
    /// top-centred in the notice layer: in the free camera's row (<see cref="RowPx"/>) while that toast is not shown,
    /// one row under it (<see cref="RowUnderPx"/>) while it is. Shown for <see cref="DurationSeconds"/> seconds; the
    /// next stop replaces the line and starts the time again. Hidden off-screen by translate on a
    /// <see cref="UsageHints.DynamicTransform"/> element, so a frame it stays hidden allocates nothing.
    /// </summary>
    internal sealed class ModStopToast
    {
        internal const double DurationSeconds = 6.0;
        internal const float RowPx = 70f, RowUnderPx = 112f;

        private static readonly Translate OnScreen = new Translate(0, 0), Hidden = new Translate(-100000, 0);

        private readonly VisualElement _host, _box;
        private readonly Label _text;
        private bool _shown;
        private double _until;
        private float _row = RowPx;

        internal ModStopToast(VisualElement parent)
        {
            _host = new VisualElement { name = "mod-stop-toast-host", pickingMode = PickingMode.Ignore };
            _host.AddToClassList("look-toast-host");
            _host.AddToClassList("mod-stop-toast-host");
            parent.Add(_host);
            _box = new VisualElement { name = "mod-stop-toast", pickingMode = PickingMode.Ignore };
            _box.AddToClassList("look-toast");
            _box.AddToClassList("mod-stop-toast");
            _box.usageHints = UsageHints.DynamicTransform | UsageHints.DynamicColor;
            _host.Add(_box);
            _text = Ui.Label(_box, "look-toast-text");
            _box.style.translate = Hidden;
        }

        internal bool Shown => _shown;
        internal string Text => _shown ? _text.text : "";
        internal double Until => _until;
        /// <summary>The row the box is on, in pixels from the top of the safe area.</summary>
        internal float Row => _row;
        internal VisualElement Host => _host;
        internal VisualElement Box => _box;
        /// <summary>Whether the box is moved off-screen (hidden by translate, as the look toast is).</summary>
        internal bool OffScreen => _box.style.translate.value.x.value != 0f;
        /// <summary>The line's element, laid out in a panel: what the box shows (for the checks).</summary>
        internal VisualElement TextElement => _text;

        /// <summary>
        /// Says a mod's toast, once (lane B544). A running mod's toast, and every other message about a mod, is the
        /// pickup feed's row. The host's toast for a mod it stopped (<paramref name="stopped"/>) is its own box while
        /// there is one (<paramref name="box"/>): whole, where nothing covers it, since a battle covers the feed and
        /// the feed's row is one line, cut. Only while there is no box is a stop the feed's row, as it was before:
        /// never both (the lead saw one stop said twice in this lane's first still, its row ending in an ellipsis).
        /// </summary>
        internal static void SayToast(bool error, bool stopped, PickupFeed? feed, ModStopToast? box, bool rowTaken,
            string row, string whole, double now)
        {
            if (stopped && box != null) box.Show(whole, rowTaken, now);
            else feed?.Add(error ? (byte)10 : (byte)1, 0, 1, row, now);
        }

        // Lane B544 review: a stop can land before the game's Ui has its box (Ui installs AfterSceneLoad, deferred
        // on the setup path; mods load and can fail at boot/first frame). It used to go to the feed's cut row while
        // the feed itself barely existed, and to the log only. Now the whole line is held -- one pending line, the
        // latest stop wins, as the box replaces -- and the Ui says it in the box when it builds, for a fresh
        // DurationSeconds from then, never both (the feed never saw it). A non-stopped toast is never held.
        private static string _pending = "";
        private static double _pendingAt;
        /// <summary>The held stop line awaiting a box (for the checks): "" when none is held.</summary>
        internal static string Pending => _pending;
        /// <summary>When the held line was said (for the checks).</summary>
        internal static double PendingAt => _pendingAt;
        /// <summary>Holds a stop for the box that is not built yet (latest wins).</summary>
        internal static void Hold(string whole, double now) { _pending = whole; _pendingAt = now; }
        /// <summary>Takes the held line (the Ui calls this as its box is built): "" when none is held.</summary>
        internal static string TakePending()
        {
            string p = _pending;
            _pending = "";
            _pendingAt = 0;
            return p;
        }

        /// <summary>Shows (or replaces) the toast for <see cref="DurationSeconds"/> seconds from <paramref name="now"/>.
        /// <paramref name="rowTaken"/>: the free camera's toast holds its row now.</summary>
        internal void Show(string text, bool rowTaken, double now)
        {
            Ui.Text(_text, text);
            _until = now + DurationSeconds;
            Place(rowTaken);
            if (_shown) return;
            _shown = true;
            _box.style.translate = OnScreen;
        }

        /// <summary>Hides the toast once its time is over, and keeps it clear of the free camera's toast. Zero
        /// allocation on every frame it stays hidden.</summary>
        internal void Tick(bool rowTaken, double now)
        {
            if (!_shown) return;
            if (now >= _until)
            {
                _until = 0;
                _shown = false;
                _box.style.translate = Hidden;
                return;
            }
            Place(rowTaken);
        }

        private void Place(bool rowTaken)
        {
            float row = rowTaken ? RowUnderPx : RowPx;
            if (row == _row) return;
            _row = row;
            _host.style.top = row;
        }
    }
}
