// FFXU (lane B395 review, small-ui-fixes): mod API 24 tests: collapsible windows (ffxu.ui.window collapsible and
// collapsed) stay behind the mod's API level, as `bare` (API 10) and `style` (API 21) do, and the bundled helper asks
// for the API it uses. 23 is lane B396's (ffxu.task, lazy primers), which landed first.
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

        // A mod on API 23 or older that passes collapsible and collapsed gets the window it always had; it still runs.
        // The fold is checked before the number, so a gate left at 23 fails on an API 23 mod's fold.
        [Test]
        public void AnOlderModPassingCollapsibleGetsTheWindowItAlwaysHad()
        {
            int[] older = { 2, 17, 22, 23 };
            foreach (int api in older)
                Write("fold-old" + api, FoldOnceScript, Toml("fold-old" + api, api));
            Write("fold-new", FoldOnceScript, Toml("fold-new", 24));
            var host = Load();
            host.Fire(ModEvent.Update);
            foreach (int api in older)
            {
                var m = host.Find("fold-old" + api);
                Assert.That(m.Running, Is.True, m.Error);
                Assert.That(m.OpenWindows, Has.Count.EqualTo(1));
                Assert.That(m.OpenWindows[0].Collapsible, Is.False, "an API " + api + " mod does not see the API 24 fields");
                Assert.That(m.OpenWindows[0].Collapsed, Is.False);
                Assert.That(m.OpenWindows[0].Title, Is.EqualTo("Airship Destinations (9/9)"), "the rest of the window is as asked");
            }
            var newest = host.Find("fold-new");
            Assert.That(newest.Running, Is.True, newest.Error);
            Assert.That(newest.OpenWindows[0].Collapsible, Is.True, "an API 24 mod folds");
            Assert.That(newest.OpenWindows[0].Collapsed, Is.True);
            // At least 24, not equal: a later API (blitz-scorers-cheat is 25, save-editor-1 is 26) must not break this; ModdingTests pins the newest.
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(24), "collapsible windows are mod API 24, after lane B396's 23");
        }

        // The bundled helper folds its window, so it asks for API 24, and this FFXU runs it.
        [Test]
        public void TheBundledAirshipHelperAsksForApi24()
        {
            string toml = File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "mods", "airship-helper", "mod.toml"));
            var manifest = ModManifest.Parse(toml, "airship-helper", out string error);
            Assert.That(manifest, Is.Not.Null, error);
            Assert.That(manifest.Api, Is.EqualTo(24));
            Assert.That(manifest.Api, Is.LessThanOrEqualTo(ModManifest.CurrentApi), "this FFXU runs the API the helper asks for");
        }
    }
}
