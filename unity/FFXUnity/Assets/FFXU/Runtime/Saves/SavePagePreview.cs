#nullable enable
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.Saves
{
    // Standalone picture fixture: no game, no game files, no save writes.
    internal static class SavePagePreview
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Show()
        {
            if (!GameSettings.Flag("no-game") || !GameSettings.Flag("save-page-preview")) return;
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("GameUiTheme");
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1280, 720);
            settings.sortingOrder = 100;
            var doc = new GameObject("Save page preview").AddComponent<UIDocument>();
            doc.panelSettings = settings;
            var root = doc.rootVisualElement;
            root.style.backgroundColor = (Color)new Color32(23, 42, 50, 255);
            root.style.alignItems = Align.Center;
            root.style.justifyContent = Justify.Center;
            var panel = new AnywhereLoadView { style = { width = Length.Percent(86), maxWidth = 660, maxHeight = Length.Percent(92),
                paddingLeft = 20, paddingRight = 20, paddingTop = 20, paddingBottom = 20,
                backgroundColor = (Color)new Color32(239, 244, 245, 255), color = (Color)new Color32(23, 42, 50, 255) } };
            root.Add(panel);
            panel.Present(new[]
            {
                new SaveEntry { label = "Quick save", saved = "2026-12-03T10:02:00Z", metadata = "{\"place\":26,\"playSeconds\":2602}" },
                new SaveEntry { label = "Before the temple at the end of the coastal trail", kept = true, saved = "2026-12-03T09:10:00Z", metadata = "{\"place\":26,\"playSeconds\":2040}" },
                new SaveEntry { label = "Autosave", Classic = true, Stock = true, saved = "2026-12-03T09:00:00Z" },
                new SaveEntry { label = "Save 1", Classic = true, Stock = true, saved = "2026-12-03T08:30:00Z" },
            }, thumbnail: entry => entry.Stock ? null : Landscape(), placeName: _ => "Besaid");
            if (GameSettings.Flag("save-page-confirm")) panel.Submit();
        }

        private static Texture2D Landscape()
        {
            var texture = new Texture2D(96, 54);
            for (var y = 0; y < 54; y++)
                for (var x = 0; x < 96; x++)
                    texture.SetPixel(x, y, y > 26 + Mathf.Sin(x * .08f) * 6
                        ? new Color(.56f, .76f, .80f) : new Color(.15f, .43f, .47f));
            texture.Apply();
            return texture;
        }
    }
}
