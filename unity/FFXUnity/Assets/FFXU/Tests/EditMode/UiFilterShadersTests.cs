// FFXU (lane B429, boss-bars-aeons): UI Toolkit filters (style.filter: blur, tint, opacity...) draw through two
// built-in hidden shaders that PanelSettings finds by name at run time. A player build keeps only shaders something
// references, and nothing references these, so Shader.Find returned null in the player: the Final Form watermark's
// blur threw ArgumentNullException("shader") every frame and drew nothing. They are always-included shaders now.
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class UiFilterShadersTests
    {
        [TestCase("Hidden/UIR/GaussianBlur")]
        [TestCase("Hidden/UIR/ColorEffect")]
        public void UiToolkitFilterShaderIsAlwaysIncludedInPlayers(string name)
        {
            var shader = Shader.Find(name);
            Assert.That(shader, Is.Not.Null, name + " exists in the editor");
            Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(shader, out string guid, out long fileId), Is.True,
                name + ": a built-in asset");
            string settings = File.ReadAllText(Path.Combine(Application.dataPath, "..", "ProjectSettings", "GraphicsSettings.asset"));
            string entry = "{fileID: " + fileId + ", guid: " + guid + ", type: 0}";
            int list = settings.IndexOf("m_AlwaysIncludedShaders:", System.StringComparison.Ordinal);
            int end = settings.IndexOf("m_PreloadedShaders:", System.StringComparison.Ordinal);
            Assert.That(list, Is.GreaterThanOrEqualTo(0));
            Assert.That(settings.Substring(list, end - list), Does.Contain(entry),
                name + " must be an always-included shader (GraphicsSettings), or style.filter draws nothing in a player: " + entry);
        }
    }
}
