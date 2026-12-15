// FFXU (lane B395 review, small-ui-fixes): mod API 23 tests: collapsible windows (ffxu.ui.window collapsible and
// collapsed) stay behind the mod's API level, as `bare` (API 10) and `style` (API 21) do, and the bundled helper asks
// for the API it uses.
using System.IO;
using FFXU.Modding;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        internal const string FoldOnceScript =
            "ffxu.on('update', function()\n" +
            "  ffxu.ui.window('w', { title = 'Airship Destinations (9/9)', collapsible = true, collapsed = true,\n" +
            "    items = { {'text', 'row'} } })\n" +
            "end)\n";

        // A mod on API 22 or older that passes collapsible and collapsed gets the window it always had; it still runs.
        [Test]
        public void AnOlderModPassingCollapsibleGetsTheWindowItAlwaysHad()
        {
            Assert.That(ModManifest.CurrentApi, Is.EqualTo(23), "collapsible windows are mod API 23");
            foreach (int api in new[] { 2, 17, 22 })
                Write("fold-old" + api, FoldOnceScript, Toml("fold-old" + api, api));
            Write("fold-new", FoldOnceScript, Toml("fold-new", 23));
            var host = Load();
            host.Fire(ModEvent.Update);
            foreach (int api in new[] { 2, 17, 22 })
            {
                var m = host.Find("fold-old" + api);
                Assert.That(m.Running, Is.True, m.Error);
                Assert.That(m.OpenWindows, Has.Count.EqualTo(1));
                Assert.That(m.OpenWindows[0].Collapsible, Is.False, "an API " + api + " mod does not see the API 23 fields");
                Assert.That(m.OpenWindows[0].Collapsed, Is.False);
                Assert.That(m.OpenWindows[0].Title, Is.EqualTo("Airship Destinations (9/9)"), "the rest of the window is as asked");
            }
            var newest = host.Find("fold-new");
            Assert.That(newest.Running, Is.True, newest.Error);
            Assert.That(newest.OpenWindows[0].Collapsible, Is.True, "an API 23 mod folds");
            Assert.That(newest.OpenWindows[0].Collapsed, Is.True);
        }

        // The bundled helper folds its window, so it asks for API 23, and this FFXU runs it.
        [Test]
        public void TheBundledAirshipHelperAsksForApi23()
        {
            string toml = File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "mods", "airship-helper", "mod.toml"));
            var manifest = ModManifest.Parse(toml, "airship-helper", out string error);
            Assert.That(manifest, Is.Not.Null, error);
            Assert.That(manifest.Api, Is.EqualTo(23));
            Assert.That(manifest.Api, Is.LessThanOrEqualTo(ModManifest.CurrentApi), "this FFXU runs the API the helper asks for");
        }
    }
}
