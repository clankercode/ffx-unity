// FFXU (lane mp-fiends-host): the example of mod API 68 in docs/modding.md, read out of the file and run.
#nullable enable
using System;
using System.IO;
using FFXU.Modding;
using FFXU.Runtime.Field;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        [Test]
        public void ModFiendsHostTheExampleInTheDocsRuns()
        {
            string? docs = null;
            for (var up = new DirectoryInfo(UnityEngine.Application.dataPath); up != null && docs == null; up = up.Parent)
            {
                string at = Path.Combine(up.FullName, "docs", "modding.md");
                if (File.Exists(at)) docs = at;
            }
            Assert.That(docs, Is.Not.Null, "docs/modding.md above the project");
            string text = File.ReadAllText(docs!).Replace("\r\n", "\n");
            int from = text.IndexOf("\n## API version 68\n", StringComparison.Ordinal);
            Assert.That(from, Is.GreaterThan(0));
            from = text.IndexOf("```lua\n", from, StringComparison.Ordinal) + 7;
            Write("roam", text.Substring(from, text.IndexOf("```", from, StringComparison.Ordinal) - from), Toml("roam", 68));
            RemoteFigures.ClockForTest = () => 1000;
            var floor = Slope();
            FieldFloor.ForTest = () => (null, FieldFloor.Reading);
            var host = Load();
            _state.HasLeader = false;
            host.Fire(ModEvent.Update);
            WalkTo(50, -25, 50, 0f);
            host.Fire(ModEvent.Update);
            Assert.That(host.Find("roam").Running, Is.True, host.Find("roam").Error);
            Assert.That(RemoteFigures.All.Count, Is.EqualTo(1));
            var f = RemoteFigures.All[0];
            Assert.That(f.Fiend, Is.GreaterThan(0));
            Assert.That(f.Playout.Count, Is.Zero, "no floor yet, no place");
            FieldFloor.ForTest = () => (floor, "");
            // it keeps the real clock and passes on ten poses a second
            var until = DateTime.UtcNow.AddSeconds(30);
            double last = double.NaN;
            for (int poses = 0; poses < 8;)
            {
                Assert.That(DateTime.UtcNow, Is.LessThan(until), "it stopped passing on poses");
                System.Threading.Thread.Sleep(5);
                _state.Update++;
                host.Fire(ModEvent.Update);
                Assert.That(host.Find("roam").Running, Is.True, host.Find("roam").Error);
                if (f.Playout.Count == 0 || f.Playout.Newest.T == last) continue;
                var p = f.Playout.Newest;
                last = p.T;
                poses++;
                Assert.That(p.Room, Is.EqualTo((int)_state.Map));
                Assert.That(floor.TrySample(p.X, p.Y, p.Z, out float y, out _), Is.True, "always on the ground");
                Assert.That(p.Y, Is.EqualTo(y).Within(0.05f));
            }
            host.UnloadAll();
        }
    }
}
