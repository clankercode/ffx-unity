#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace FFXU.Editor
{
    /// <summary>
    /// Lane R6: the rule that keeps an imported level (the game's data, converted) out of the project and every player
    /// build. The level import writes only under the repository's ignored <c>.scratch/level-import/</c>; nothing of a
    /// room may ever be an asset under <c>Assets/</c> or be referenced by a scene that is built.
    /// </summary>
    public static class LevelImportGuard
    {
        /// <summary>The file types the importer writes or the game's textures come in.</summary>
        private static readonly string[] Extensions = { ".glb", ".gltf", ".dds", ".ktx2" };

        /// <summary>
        /// Whether an asset path may not be in the project or a build: a glTF, DDS or KTX2 file anywhere, or any path
        /// through the level import's or the scratch folder (<c>level-import</c>, <c>.scratch</c>).
        /// </summary>
        public static bool Forbidden(string? assetPath)
        {
            if (string.IsNullOrWhiteSpace(assetPath)) return false;
            string p = assetPath!.Trim().Replace('\\', '/').ToLowerInvariant();
            foreach (var e in Extensions)
                if (p.EndsWith(e, StringComparison.Ordinal)) return true;
            if (p.Contains("level-import")) return true;
            return p == ".scratch" || p.StartsWith(".scratch/", StringComparison.Ordinal) || p.Contains("/.scratch/") || p.EndsWith("/.scratch", StringComparison.Ordinal);
        }

        /// <summary>
        /// Every forbidden path among <paramref name="assets"/>, <paramref name="scenes"/> and each scene's
        /// dependencies (<paramref name="dependencies"/>, null: none), each once, as "what: path".
        /// </summary>
        public static List<string> Violations(IEnumerable<string> assets, IEnumerable<string> scenes, Func<string, string[]>? dependencies)
        {
            var found = new List<string>();
            var seen = new HashSet<string>();
            void Add(string what, string path) { if (seen.Add(what + path)) found.Add(what + ": " + path); }
            foreach (var a in assets) if (Forbidden(a)) Add("asset", a);
            foreach (var s in scenes)
            {
                if (Forbidden(s)) Add("scene", s);
                if (dependencies == null) continue;
                foreach (var d in dependencies(s)) if (Forbidden(d)) Add("scene " + s + " uses", d);
            }
            return found;
        }

        /// <summary>The project's assets and scenes checked by the build guard (the whole <c>Assets/</c> tree).</summary>
        public static List<string> CheckProject()
        {
            var assets = AssetDatabase.GetAllAssetPaths().Where(p => p.StartsWith("Assets/", StringComparison.Ordinal));
            var scenes = new HashSet<string>();
            foreach (var s in EditorBuildSettings.scenes) if (s.enabled && !string.IsNullOrEmpty(s.path)) scenes.Add(s.path);
            // the build scripts pass their scenes directly (BuildChecks): check every scene in the project
            foreach (var guid in AssetDatabase.FindAssets("t:Scene", new[] { "Assets" })) scenes.Add(AssetDatabase.GUIDToAssetPath(guid));
            return Violations(assets, scenes, s => AssetDatabase.GetDependencies(s, true));
        }
    }

    /// <summary>Fails every player build that would carry an imported level (lane R6).</summary>
    internal sealed class LevelImportBuildGuard : IPreprocessBuildWithReport
    {
        public int callbackOrder => -100;

        public void OnPreprocessBuild(BuildReport report)
        {
            var bad = LevelImportGuard.CheckProject();
            if (bad.Count > 0)
                throw new BuildFailedException($"FFXU build guard: imported level data would reach the build ({bad.Count}): " +
                    string.Join("; ", bad.Take(10)) + (bad.Count > 10 ? "; ..." : ""));
            Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", "FFXU build guard: no imported level in the build");
        }
    }
}
