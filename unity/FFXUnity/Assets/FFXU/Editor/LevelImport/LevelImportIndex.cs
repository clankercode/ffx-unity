#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Editor
{
    /// <summary>
    /// Lane R6: the imported room's materials, kept in memory only (no asset, no component on the scene's objects):
    /// what the browser lists and the batch import logs. Lost on a domain reload; import the room again then.
    /// </summary>
    internal sealed class LevelImportIndex : IDisposable
    {
        internal sealed class MaterialRow
        {
            public int Index;
            public string Texture = "";
            public string TexturePath = "";
            public string Effect = "";
            public string AlphaMode = "";
            public bool Blend, TwoSided, Water;
            public int Triangles;
            public string? CensusClass;
            public Texture2D? Thumbnail;
            public Material? Material;
            public readonly List<Renderer> Renderers = new();
            public bool Foliage => LevelImportCensus.IsFoliage(CensusClass);
        }

        /// <summary>The room imported last (null: none in this editor session).</summary>
        public static LevelImportIndex? Current { get; private set; }

        public string Room = "", Level = "", GlbPath = "";
        public bool HasCensus;
        public GameObject? Root;
        public readonly List<MaterialRow> Materials = new();
        public int RendererCount;
        internal readonly List<UnityEngine.Object> Owned = new();
        internal IDisposable? Import;

        public static void SetCurrent(LevelImportIndex? index)
        {
            if (Current != null && Current != index) Current.Dispose();
            Current = index;
        }

        public void Dispose()
        {
            if (Root != null) UnityEngine.Object.DestroyImmediate(Root);
            foreach (var o in Owned) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            Owned.Clear();
            Import?.Dispose();
            Import = null;
        }
    }
}
