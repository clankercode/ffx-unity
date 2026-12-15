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
        internal string Help = "", Count = "", Message, Tip = "";
        internal (string Text, string Yes, string No)? Question;
        internal int Focus = -1, Button, Version, Shown, QuestionSeq, AutosaveSeq;
        internal double TipUntil, AutosaveUntil;
        private double _moviesAt;
        private int _lastSequence;

        internal void Poll(FfxGame game, double now)
        {
            if (game.FlashCallsPending() != 0)
                foreach (var call in game.FlashCalls()) Apply(call, now);
            if (now < _moviesAt) return;
            _moviesAt = now + 0.25;
            _lastSequence = game.PollFlashMovies(_lastSequence, out int chocoboSeq);
            if (chocoboSeq > 0) { AutosaveSeq = chocoboSeq; AutosaveUntil = now + 3; }
        }

        private void Apply(FlashCall c, double now)
        {
            if (c.Movie.StartsWith("box", StringComparison.Ordinal) && c.Function == "OnPlay")
            {
                Tip = MessageView.Clean(c.Arg(1).Replace("@el@", "\n")); TipUntil = now + 4;
                Debug.Log($"ffx: tip: {Tip}");
            }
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
                case "showPopUpWithBtn": Question = (c.Arg(0), c.Arg(1), c.Arg(2)); Button = c.Arg(3) == "true" ? 0 : 1; QuestionSeq++; break;
                case "changeSelectedBtn": Button ^= 1; break;
                case "hidePopUpWithBtn": Question = null; break;
            }
        }

        internal sealed class SaveItem
        {
            internal readonly string Text;
            /// <summary>Lane B391: actual FFX save file slot number (0 = autosave, 1..200 = numbered slot, -1 unknown).</summary>
            internal readonly int SlotNumber;
            internal SaveItem(FlashCall c)
            {
                string slot = c.Arg(10).Length > 0 ? c.Arg(10) : c.Arg(1);
                Text = c.Arg(11).Length > 0 && c.Arg(3).Length == 0 ? c.Arg(11)
                    : $"{slot}   {c.Arg(2)}   {c.Arg(3)}\n{c.Arg(4)}    {c.Arg(5)}";
                SlotNumber = ParseSlotNumber(c.Arg(1), c.Arg(10));
            }

            private static int ParseSlotNumber(string arg1, string arg10)
            {
                // m5a_savedata.rs puts the localized "Auto-Save" label in arg10 when picture > 0 (slot 0).
                if (arg10.Length > 0) return 0;
                int val = 0;
                bool any = false;
                for (int i = 0; i < arg1.Length; i++)
                {
                    char ch = arg1[i];
                    if (ch >= '0' && ch <= '9') { val = val * 10 + (ch - '0'); any = true; }
                    else if (any) break;
                }
                return any && val >= 0 && val <= 999 ? val : -1;
            }
        }
    }
}
