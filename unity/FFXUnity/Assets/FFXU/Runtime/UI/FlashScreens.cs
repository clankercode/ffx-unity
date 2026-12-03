using System;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime.UI
{
    internal sealed class FlashScreens
    {
        internal readonly SortedDictionary<int, SaveItem> Items = new();
        internal string Help = "", Count = "", Message, EscMessage, Tip = "";
        internal (string Text, string Yes, string No)? Question;
        internal int Focus = -1, Button, Version, Shown, AutosaveSeq;
        internal double TipUntil, AutosaveUntil;
        private double _moviesAt;
        private int _lastSequence;

        internal void Poll(FfxGame game, double now)
        {
            if (game.FlashCallsPending() != 0)
                foreach (var call in game.FlashCalls()) Apply(call, now);
            if (now < _moviesAt) return;
            _moviesAt = now + 0.25;
            int newest = _lastSequence;
            foreach (var movie in game.FlashMovies())
            {
                newest = Math.Max(newest, movie.Seq);
                if (movie.Seq <= _lastSequence) continue;
                if (movie.Name == "chocobo.swf") { AutosaveSeq = movie.Seq; AutosaveUntil = now + 3; }
            }
            _lastSequence = newest;
        }

        private void Apply(FlashCall c, double now)
        {
            if (c.Movie.StartsWith("box", StringComparison.Ordinal) && c.Function == "OnPlay")
            {
                Tip = MessageView.Clean(c.Arg(1).Replace("@el@", "\n")); TipUntil = now + 4;
                Debug.Log($"ffx: tip: {Tip}");
            }
            if (c.Movie == "escmenu.swf" && c.Function == "showPopUpStd") EscMessage = c.Arg(0);
            if (!c.Movie.StartsWith("saveload", StringComparison.Ordinal)) return;
            Version++;
            switch (c.Function)
            {
                case "showSaveLoad": Shown++; break;
                case "clearSaveLoad": Items.Clear(); Focus = -1; Question = null; Message = null; break;
                case "addSaveLoadItem":
                    if (double.TryParse(c.Arg(0), NumberStyles.Float, CultureInfo.InvariantCulture, out var i) && i >= 0 && i <= 9999)
                        Items[(int)i] = new SaveItem(c); break;
                case "setSaveLoadHelpText": Help = c.Arg(0); Count = c.Arg(1); break;
                case "setSaveLoadFocus": Focus = int.TryParse(c.Arg(0), out var f) ? f : -1; break;
                case "showPopUpStd": Message = c.Arg(0); break;
                case "hidePopUpStd": Message = null; break;
                case "showPopUpWithBtn": Question = (c.Arg(0), c.Arg(1), c.Arg(2)); Button = c.Arg(3) == "true" ? 0 : 1; break;
                case "changeSelectedBtn": Button ^= 1; break;
                case "hidePopUpWithBtn": Question = null; break;
            }
        }

        internal sealed class SaveItem
        {
            internal readonly string Text;
            internal SaveItem(FlashCall c)
            {
                string slot = c.Arg(10).Length > 0 ? c.Arg(10) : c.Arg(1);
                Text = c.Arg(11).Length > 0 && c.Arg(3).Length == 0 ? c.Arg(11)
                    : $"{slot}   {c.Arg(2)}   {c.Arg(3)}\n{c.Arg(4)}    {c.Arg(5)}";
            }
        }
    }
}
