using FFXU.Runtime.Setup;
using UnityEditor;
using UnityEngine;

namespace FFXU.Editor
{
    /// <summary>
    /// FFXU › Generate setup sea stills: renders the welcome's sea at time 0 into its baked stills (16:9 and 21:9) in
    /// Runtime/Setup/Resources. Needs an editor with graphics; without one, run the player with
    /// <c>--setup-sea-stills=DIR</c> (on the test box) and copy the two PNGs in.
    /// </summary>
    public static class SetupSeaStills
    {
        private const string Folder = "Assets/FFXU/Runtime/Setup/Resources";

        [MenuItem("FFXU/Generate setup sea stills")]
        public static void GenerateStills()
        {
            foreach (var file in SetupSea.Generate(System.IO.Path.GetFullPath(Folder))) Debug.Log($"FFXU generated {file}");
            AssetDatabase.Refresh();
        }
    }
}
