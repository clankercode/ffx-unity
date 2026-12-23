// FFXU (lane B610, mod-ui-repairs): the faults of the plugin windows' review, each on the real Lua and a laid-out panel.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using FFXU.Api;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private const BindingFlags B610Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

        /// <summary>One mod's windows in a laid-out 1280×720 panel.</summary>
        private sealed class B610Stage : IDisposable
        {
            internal readonly ToastPanel Panel = new ToastPanel();
            internal readonly ModWindows Views;
            internal readonly ModHost Host;
            internal readonly ModHost.Mod Mod;
            private int _frame;

            internal B610Stage(ModHost host, string mod)
            {
                Host = host;
                Mod = host.Find(mod);
                Assert.That(Mod.Running, Is.True, Mod.Error);
                Views = new ModWindows(host);
                Views.AttachForTest(Panel.Root);
                Tick(4);
            }

            internal void Tick(int frames = 3)
            {
                for (int i = 0; i < frames; i++)
                {
                    Views.TickAnchored(new Snapshot(), hidden: false, battle: false, gameMenu: false, now: 1.0 + ++_frame / 60.0, paused: false);
                    Panel.Layout();
                }
            }

            internal ModWindow Window(string id = "w") => Mod.OpenWindows.First(w => w.Id == id);
            internal VisualElement Root(string id = "w") => Views.RootOfForTest(Window(id));
            internal VisualElement Item(int index, string id = "w")
            {
                object view = View(id);
                return ((List<VisualElement>)view.GetType().GetField("Items", B610Any).GetValue(view))[index];
            }
            private object View(string id)
            {
                var views = (System.Collections.IDictionary)typeof(ModWindows).GetField("_views", B610Any).GetValue(Views);
                return views[Window(id)];
            }
            internal void Hover(string id = "w") => typeof(ModWindows).GetField("_hover", B610Any).SetValue(Views, View(id));
            internal void Pad() => typeof(ModWindows).GetMethod("GamepadScroll", B610Any).Invoke(Views, null);
            internal void Run(string action)
            {
                Assert.That(Host.RunAction(Mod.Id, action), Is.Null);
                Assert.That(Mod.Running, Is.True, Mod.Error);
                Tick();
            }

            public void Dispose()
            {
                // the view lets its pictures go with Destroy, which edit mode refuses
                var pictures = (Dictionary<string, Texture2D>)typeof(ModWindows).GetField("_images", B610Any).GetValue(Views);
                foreach (var t in pictures.Values) if (t != null) UnityEngine.Object.DestroyImmediate(t);
                pictures.Clear();
                typeof(ModWindows).GetMethod("Dispose", B610Any).Invoke(Views, null);
                Panel.Dispose();
                Host.UnloadAll();
            }
        }

        private B610Stage B610(string id, string lua, int api = 0)
        {
            Write(id, lua, Toml(id, api == 0 ? ModManifest.CurrentApi : api));
            return new B610Stage(Load(), id);
        }

        private int B610Said(string mod, string text) => _services.Calls.Count(c => c == "log " + mod + ": " + text);

        /// <summary>All an element shows: its texts, sizes and colours, and its children's.</summary>
        private static string B610Look(VisualElement e)
        {
            var b = new StringBuilder();
            void Walk(VisualElement x)
            {
                if (x.resolvedStyle.display == DisplayStyle.None) return;
                b.Append(x.GetType().Name).Append(' ').Append(x.name).Append(' ')
                    .Append(x.layout.width.ToString("0")).Append('x').Append(x.layout.height.ToString("0"))
                    .Append(' ').Append(x.resolvedStyle.backgroundColor);
                if (x is TextElement t) b.Append(" '").Append(t.text).Append('\'');
                b.Append('\n');
                for (int i = 0; i < x.hierarchy.childCount; i++) Walk(x.hierarchy[i]);
            }
            Walk(e);
            return b.ToString();
        }

        // ---- R1: a chart where another kind stood ------------------------------------------------------------------

        [Test]
        public void B610AChartDrawnWhereAnotherKindStoodIsDrawn()
        {
            using var s = B610("chart", @"
                ffxu.ui.window('w', { title = 'W', show = 'always', items = { {'text', 'before'} } })
                ffxu.menu.action('go', 'Go', function()
                  ffxu.ui.window('w', { title = 'W', show = 'always', items = { {'flow', { nodes = { { id = 'a', label = 'Alpha' } } } } } })
                end)");
            s.Run("go");
            Assert.That(s.Root().Q("flow-node-a"), Is.Not.Null, B610Look(s.Root()));
        }
    }
}
