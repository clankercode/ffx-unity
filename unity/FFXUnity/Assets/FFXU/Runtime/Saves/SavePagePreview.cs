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
            settings.referenceResolution = SafeArea.Reference(Screen.width, Screen.height);
            settings.screenMatchMode = PanelScreenMatchMode.Expand;
            // lane B280: drawn at the Interface scale as the game's own Load page (--ui-scale=P for pictures)
            if (InterfaceScale.Parse(GameSettings.Arg("ui-scale")) is float runScale)
                UserSettings.Current.UiScale = runScale;
            settings.scale = InterfaceScale.Current;
            settings.sortingOrder = PanelSortOrder.SavePagePreview;
            var doc = new GameObject("Save page preview").AddComponent<UIDocument>();
            doc.panelSettings = settings;
            var root = doc.rootVisualElement;
            root.style.backgroundColor = (Color)new Color32(23, 42, 50, 255);
            root.style.alignItems = Align.Center;
            root.style.justifyContent = Justify.Center;
            root.AddToClassList("ui-game");
            var theme = Resources.Load<StyleSheet>("ffxu");
            if (theme != null) root.styleSheets.Add(theme);
            var panel = new AnywhereLoadView();
            root.Add(panel);
            panel.Present(new[]
            {
                new SaveEntry { label = "Quick save", sequence = 24, saved = "2026-12-03T10:02:00Z", metadata = "{\"place\":26,\"playSeconds\":2602}" },
                new SaveEntry { label = "Before the temple at the end of the coastal trail", kept = true, sequence = 23, saved = "2026-12-03T09:10:00Z", metadata = "{\"place\":26,\"playSeconds\":2040}" },
                new SaveEntry { label = "Autosave", Classic = true, Stock = true, saved = "2026-12-03T09:00:00Z" },
                new SaveEntry { label = "Save 1", Classic = true, Stock = true, saved = "2026-12-03T08:30:00Z" },
            }, thumbnail: entry => entry.Stock ? null : Landscape());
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
