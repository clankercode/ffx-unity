// FFXU (lane B463a, airship-world-map): gives the 3D world-map screen (FFXU.Runtime, which cannot reference
// this assembly) the localized destination names that the API-17 text cache already reads from game text.
// No game text is stored: names are read from the player's install at run time.
using FFXU.Runtime.AirshipMap;
using UnityEngine;

namespace FFXU.Modding
{
    internal static class AirshipMapNames
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install() => AirshipMapData.NameForBit = NameForBit;

        private static string NameForBit(int bit) => ModRuntime.Instance != null ? ModRuntime.Instance.AirshipDestinationName(bit) : "";
    }
}
