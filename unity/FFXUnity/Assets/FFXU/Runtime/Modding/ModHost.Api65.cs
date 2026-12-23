// FFXU (lane B609, mp-place): mod API 65: the game's place index (ffxu.state.place), the number its save screens and
// ffxu.places.name (API 27) name a place by. Read-only and ungated: the name itself has been in map_name since API 1.
#nullable enable
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>The place mods see: its index and its name, always written together so that the two agree.</summary>
    public static class ModPlace
    {
        /// <summary>
        /// Takes one reading of the game's place (<c>FfxGame.SavePlace</c>: the forced place, else the save's; 0 or -1 for
        /// none) into <paramref name="state"/>. <paramref name="last"/> is the index of the last reading: an equal one
        /// changes nothing and asks for no name; <c>int.MinValue</c> makes the next one count (a new text language).
        /// An index past <see cref="ModHost.MaxPlaceIndex"/>, which <c>ffxu.places.name</c> refuses, is none.
        /// </summary>
        public static void Read(ModState state, ref int last, int savePlace, IModPlaces names)
        {
            int place = savePlace > 0 && savePlace <= ModHost.MaxPlaceIndex ? savePlace : 0;
            if (place == last) return;
            last = place;
            state.MapName = place == 0 ? "" : names.PlaceName(place) ?? "";
            state.Place = place;
        }

        /// <summary>Mods go off: no place and no name, and the next reading counts, so the next mods to load do not start
        /// in the place the player was in when they went off.</summary>
        public static void Reset(ModState state, out int last)
        {
            state.Place = 0;
            state.MapName = "";
            last = int.MinValue;
        }
    }

    public sealed partial class ModHost
    {
        /// <summary>API 65's part of the state. It keeps nothing of its own on the mod, so there is no StopApi65.</summary>
        private void PushState65(Mod m, bool all)
        {
            if (!all && m.Pushed.Place == _state.Place) return;
            m.Pushed.Place = _state.Place;
            m.State.Set("place", PlaceValue(_state.Place));
        }

        /// <summary>The place at the last <see cref="PollPlace"/>; 0 none, as before the game was read.</summary>
        private int _placeSeen;

        /// <summary>
        /// Each frame: <c>place_changed(place, old_place)</c> when the index is not the last frame's, nil for none. The
        /// index moves only when <see cref="ModPlace.Read"/> moves it, so this follows map_name's rule. Unlike
        /// <c>scene_changed</c>, the first place read is a change too: a mod that loaded before it saw nil, and what a mod
        /// saw at its load plus the events is always where the player is.
        /// </summary>
        public void PollPlace()
        {
            int now = _state.Place, old = _placeSeen;
            if (now == old) return;
            _placeSeen = now;
            if (Handles(ModEvent.PlaceChanged)) Fire(ModEvent.PlaceChanged, PlaceValue(now), PlaceValue(old), DynValue.Nil, 2);
        }

        private static DynValue PlaceValue(int place) => place > 0 ? DynValue.NewNumber(place) : DynValue.Nil;
    }
}
