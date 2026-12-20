// FFXU (lane B572, airship-map-fixes): owner-held hides of the game's own models by name. A screen of ours that stands
// in for one of the game's (the airship destination board in its Glass or Minimal look) can hold the game's marks for
// that screen out of the drawn frame, here the NavMap's yellow ball trail and red route arrow, without touching the
// game's state: the actors stay in the game's memory, its script keeps moving them, and only FFXU's drawing of them is
// skipped (StateView3D leaves their nodes inactive, so no draw, shadow or outline either). Several owners may hold at
// once; a model draws again only when no owner holds it. Same shape as MapLayers.SetUiOverlayHidden (lane B463b).
#nullable enable
using System;
using System.Collections.Generic;

namespace FFXU.Runtime
{
    internal static class GameModelHolds
    {
        private static readonly Dictionary<object, string[]> Holds = new Dictionary<object, string[]>();
        private static int _count;

        /// <summary>True while any owner holds a model hidden (a cheap test before the per-actor lookup).</summary>
        internal static bool Any => _count > 0;

        /// <summary>
        /// <paramref name="owner"/> holds the game's models named in <paramref name="models"/> out of the drawn frame;
        /// <paramref name="hidden"/> false (or an empty list) lets its hold go. A new hold from the same owner replaces
        /// its old one.
        /// </summary>
        internal static void Set(object owner, bool hidden, string[]? models)
        {
            if (owner == null) return;
            if (hidden && models != null && models.Length > 0) Holds[owner] = models;
            else Holds.Remove(owner);
            _count = Holds.Count;
        }

        /// <summary>Whether some owner holds the game's model <paramref name="model"/> hidden. Allocation 0.</summary>
        internal static bool Hidden(string? model)
        {
            if (_count == 0 || string.IsNullOrEmpty(model)) return false;
            foreach (var list in Holds.Values)
                for (int i = 0; i < list.Length; i++)
                    if (string.Equals(list[i], model, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>Tests: no owner holds anything.</summary>
        internal static void ClearForTest()
        {
            Holds.Clear();
            _count = 0;
        }

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnLoad() => ClearForTest();
    }
}
