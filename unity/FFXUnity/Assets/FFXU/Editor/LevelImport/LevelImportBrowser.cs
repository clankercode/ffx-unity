#nullable enable
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace FFXU.Editor
{
    /// <summary>
    /// Lane R6: FFXU › Level import › Browser. Lists the imported room's materials (index, texture, effect, alpha mode,
    /// blend, two-sided, triangles, census class, a thumbnail) with a text filter and a "foliage only" toggle; a button
    /// selects and frames the renderers that use a material.
    /// </summary>
    internal sealed class LevelImportBrowser : EditorWindow
    {
        private const float Thumb = 56;
        private string _filter = "";
        private bool _foliageOnly;
        private Vector2 _scroll;

        public static void Open()
        {
            var w = GetWindow<LevelImportBrowser>("Level import");
            w.minSize = new Vector2(520, 240);
            w.Show();
        }

        private void OnGUI()
        {
            var index = LevelImportIndex.Current;
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("Import room...", EditorStyles.toolbarButton, GUILayout.Width(100))) LevelImportPrompt.Open();
                GUILayout.Space(6);
                _filter = GUILayout.TextField(_filter, EditorStyles.toolbarSearchField, GUILayout.MinWidth(120));
                _foliageOnly = GUILayout.Toggle(_foliageOnly, "Foliage only", EditorStyles.toolbarButton, GUILayout.Width(90));
            }
            if (index == null || index.Root == null)
            {
                EditorGUILayout.HelpBox("No room imported in this editor session. FFXU › Level import › Import room... " +
                    "(the index is kept in memory only; import again after a script reload).", MessageType.Info);
                return;
            }
            var rows = index.Materials.Where(m => Matches(m)).ToList();
            EditorGUILayout.LabelField($"{index.Room} ({index.Level}): {index.Materials.Count} materials, {index.RendererCount} renderers; " +
                $"census {(index.HasCensus ? "found" : "none: run tools/foliage-census.py")}; showing {rows.Count}", EditorStyles.miniBoldLabel);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            foreach (var m in rows) Row(m);
            EditorGUILayout.EndScrollView();
        }

        private bool Matches(LevelImportIndex.MaterialRow m)
        {
            if (_foliageOnly && !m.Foliage) return false;
            if (string.IsNullOrWhiteSpace(_filter)) return true;
            string f = _filter.Trim();
            bool Has(string? s) => s != null && s.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0;
            return Has(m.Index.ToString()) || Has(m.Texture) || Has(m.TexturePath) || Has(m.Effect) || Has(m.AlphaMode) || Has(m.CensusClass);
        }

        private static void Row(LevelImportIndex.MaterialRow m)
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                var rect = GUILayoutUtility.GetRect(Thumb, Thumb, GUILayout.Width(Thumb), GUILayout.Height(Thumb));
                if (m.Thumbnail != null) EditorGUI.DrawTextureTransparent(rect, m.Thumbnail, ScaleMode.ScaleToFit);
                else EditorGUI.LabelField(rect, "no texture", EditorStyles.centeredGreyMiniLabel);
                using (new EditorGUILayout.VerticalScope())
                {
                    EditorGUILayout.LabelField($"#{m.Index}  {m.Texture}", EditorStyles.boldLabel);
                    EditorGUILayout.LabelField($"effect {(m.Effect.Length > 0 ? m.Effect : "(none)")}", EditorStyles.miniLabel);
                    EditorGUILayout.LabelField($"alpha {m.AlphaMode}{(m.Blend ? ", blend" : "")}{(m.TwoSided ? ", two-sided" : "")}" +
                        $"{(m.Water ? ", water" : "")}; {m.Triangles} tris; {m.Renderers.Count} renderers; class {m.CensusClass ?? "-"}", EditorStyles.miniLabel);
                }
                using (new EditorGUI.DisabledScope(m.Renderers.Count == 0))
                    if (GUILayout.Button("Select", GUILayout.Width(60), GUILayout.Height(Thumb - 6))) Select(m);
            }
        }

        private static void Select(LevelImportIndex.MaterialRow m)
        {
            var objects = m.Renderers.Where(r => r != null).Select(r => (UnityEngine.Object)r.gameObject).ToArray();
            Selection.objects = objects;
            if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.FrameSelected();
        }
    }

    /// <summary>The room to import (FFXU › Level import › Import room...).</summary>
    internal sealed class LevelImportPrompt : EditorWindow
    {
        private string _room = "";

        public static void Open()
        {
            var w = GetWindow<LevelImportPrompt>(true, "Import room", true);
            w._room = EditorPrefs.GetString(LevelImport.RoomPref, "/map/bsil/bsil03/");
            w.minSize = w.maxSize = new Vector2(420, 110);
            w.ShowUtility();
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Level path or name (/map/bsil/bsil03/, bsil03):");
            _room = EditorGUILayout.TextField(_room);
            EditorGUILayout.HelpBox("Converted into .scratch/level-import/ and opened in a new untitled scene. Never save it under Assets/.", MessageType.None);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Cancel", GUILayout.Width(80))) Close();
                using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(_room)))
                    if (GUILayout.Button("Import", GUILayout.Width(80)))
                    {
                        string room = _room.Trim();
                        EditorPrefs.SetString(LevelImport.RoomPref, room);
                        Close();
                        try
                        {
                            LevelImport.Import(room, null, interactive: true);
                            LevelImportBrowser.Open();
                        }
                        catch (OperationCanceledException e) { Debug.Log(e.Message); }
                        catch (Exception e)
                        {
                            Debug.LogException(e);
                            EditorUtility.DisplayDialog("Level import", e.Message, "OK");
                        }
                    }
            }
        }
    }
}
