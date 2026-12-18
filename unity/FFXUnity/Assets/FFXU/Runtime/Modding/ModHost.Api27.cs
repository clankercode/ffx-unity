// FFXU (lane B399, primer-guide): mod API 27 — the game's own place names by place index (ffxu.places.name), so a mod
// can name any room in the player's language without carrying the game's text, and a window's on_fold callback, so a
// mod can keep a player's fold of a collapsible window (API 24) for the session. 25 is blitz-scorers-cheat's, 26 is
// lane B416 save-editor-1's.
using System;
using System.Collections.Generic;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>
    /// API 27: the game's place-name dictionary (the names the save screens and the map show), by place index. Kept apart
    /// from <see cref="IModServices"/> so older test fakes compile unchanged. Main thread only.
    /// </summary>
    public interface IModPlaces
    {
        /// <summary>The place's name in the game's current language, cleaned of text tags; "" when the game has none for
        /// <paramref name="index"/>; null when no game is loaded.</summary>
        string PlaceName(int index);
        /// <summary>The game's text language code ("us", "jp", ...): the names change with it.</summary>
        string PlaceLanguage { get; }
    }

    public sealed partial class ModHost
    {
        /// <summary>The place indices the game's dictionary can hold (its save-screen place word is 16 bits; the game uses
        /// fewer than 400).</summary>
        public const int MaxPlaceIndex = 1023;
        /// <summary>Different place names one mod may ask for in one language (a guide naming every room it covers needs
        /// a few dozen); more answer nil with a reason.</summary>
        public const int MaxPlacesPerMod = 256;

        private static readonly DynValue PlacesUnavailableAnswer =
            DynValue.NewTuple(DynValue.Nil, DynValue.NewString("place names are not available in this FFXU"));
        private static readonly DynValue PlacesNoGameAnswer =
            DynValue.NewTuple(DynValue.Nil, DynValue.NewString("no game is loaded"));
        private static readonly DynValue PlacesTooManyAnswer =
            DynValue.NewTuple(DynValue.Nil, DynValue.NewString("a mod may name " + MaxPlacesPerMod + " places at most"));

        public sealed partial class Mod
        {
            /// <summary>API 27: the names this mod asked for, in <see cref="PlacesLanguage"/> (cleared when it changes).</summary>
            internal readonly Dictionary<int, DynValue> PlaceNames = new Dictionary<int, DynValue>();
            internal string PlacesLanguage = "";
        }

        private void Api27(Mod m, Table ffxu)
        {
            var places = new Table(m.Script);
            places.Set("name", DynValue.NewCallback((c, a) => PlaceNameOf(m, a), "name"));
            ffxu.Set("places", ReadOnly(m, places, "ffxu.places"));
        }

        private DynValue PlaceNameOf(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(8);
            var v = a.AsType(0, "name", DataType.Number);
            double d = v.Number;
            if (double.IsNaN(d) || d != Math.Floor(d) || d < 1 || d > MaxPlaceIndex)
                throw new ScriptRuntimeException($"ffxu.places.name: the place index must be a whole number 1..{MaxPlaceIndex}");
            int index = (int)d;
            if (_services is not IModPlaces svc) return PlacesUnavailableAnswer;
            string language = svc.PlaceLanguage ?? "";
            if (!string.Equals(language, m.PlacesLanguage, StringComparison.Ordinal))
            {
                m.PlaceNames.Clear();
                m.PlacesLanguage = language;
            }
            if (m.PlaceNames.TryGetValue(index, out var known)) return known;
            if (m.PlaceNames.Count >= MaxPlacesPerMod) return PlacesTooManyAnswer;
            string name;
            if (m.Budget.Active) m.Budget.BeginHost();
            try { name = svc.PlaceName(index); }
            finally { if (m.Budget.Active) m.Budget.EndHost(); }
            if (name == null) return PlacesNoGameAnswer;
            var value = DynValue.NewString(Clip(name, ItemTextLength));
            m.PlaceNames[index] = value;
            return value;
        }

        /// <summary>API 27: the player folded or unfolded <paramref name="w"/> by its title; its mod's <c>on_fold</c>
        /// gets the new state (true while folded). Called by the view after the click.</summary>
        public void WindowFolded(ModWindow w)
        {
            var m = Find(w.ModId);
            if (m == null || !m.Running || !m.Windows.Contains(w) || w.OnFold == null) return;
            PushState(m);
            m.Args1[0] = DynValue.NewBoolean(w.Collapsed);
            Invoke(m, w.OnFold, m.Args1, EventBudgetMs, "on_fold");
        }

        /// <summary>A click on a collapsible window's title (the view and the tests): folds or unfolds it, as the
        /// player's own, then tells the mod (API 27).</summary>
        public void ToggleFold(ModWindow w)
        {
            if (w == null || !w.Collapsible) return;
            w.Collapsed = !w.Collapsed;
            w.LayoutDirty = true;     // every caller's fold is drawn (the view's own click also applies it at once)
            if (w.Remember) RememberFold(w.ModId, w.Id, w.CollapsedAsked, w.Collapsed); // lane B538: kept like a place or a size
            WindowFolded(w);
        }
    }
}
