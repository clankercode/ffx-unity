// FFXU (lane B429, boss-bars-aeons): UI Toolkit filters (style.filter: blur, tint, opacity...) draw through two
// built-in hidden shaders that PanelSettings finds by name at run time. A player build keeps only shaders something
// references, and nothing references these, so Shader.Find returned null in the player: the Final Form watermark's
// blur threw ArgumentNullException("shader") every frame and drew nothing. They are always-included shaders now.
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using FFXU.Runtime.UI;

namespace FFXU.Tests
{
    public sealed class UiFilterShadersTests
    {
        [TestCase(UiFilterShaderWarmup.BlurShaderName)]
        [TestCase(UiFilterShaderWarmup.ColorShaderName)]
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

        // Lane B491 (boss-bars-nits): the player compiles these shaders' variants the first time a filtered element is
        // drawn (a possible hitch at the first FINAL FORM watermark), so both are warmed at boot and the boot log says so.
        [Test]
        public void FilterShadersAreWarmedAtBootAfterTheFirstSceneLoads()
        {
            MethodInfo boot = typeof(UiFilterShaderWarmup)
                .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .Single(m => m.GetCustomAttribute<RuntimeInitializeOnLoadMethodAttribute>() != null);
            Assert.That(boot.GetCustomAttribute<RuntimeInitializeOnLoadMethodAttribute>().loadType,
                Is.EqualTo(RuntimeInitializeLoadType.AfterSceneLoad), "warmed at boot, like the other prewarmed shaders");

            Assert.That(UiFilterShaderWarmup.WarmUp(), Is.True, UiFilterShaderWarmup.BootLine());
            Assert.That(UiFilterShaderWarmup.BlurWarmed && UiFilterShaderWarmup.ColorWarmed, Is.True);
            Assert.That(UiFilterShaderWarmup.VariantCount, Is.GreaterThanOrEqualTo(2), "a variant per shader at least");

            // The boot log line names both shaders, warmed, with the count and the time
            string line = UiFilterShaderWarmup.BootLine();
            Assert.That(line, Does.StartWith("ffx ui: UI filter shaders "));
            Assert.That(line, Does.Contain(UiFilterShaderWarmup.BlurShaderName + " warmed"));
            Assert.That(line, Does.Contain(UiFilterShaderWarmup.ColorShaderName + " warmed"));
            Assert.That(line, Does.Contain(UiFilterShaderWarmup.VariantCount.ToString() + " variants, "));
            Assert.That(line, Does.Not.Contain("NOT FOUND").And.Not.Contain("not warmed"));

            // The shaders' keywords cannot be read at run time, and the line must not pretend otherwise
            Assert.That(line, Does.Contain("warmed with no keywords"));
        }
    }
}
