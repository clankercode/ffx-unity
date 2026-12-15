// FFXU (lane B395 review, small-ui-fixes): the collapsible window as drawn (mod API 23): the title's mark, the hidden
// body, the click that folds and unfolds, and a plain window left as it was.
using FFXU.Modding;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private static void ClickTitle(VisualElement title, int button)
        {
            using (var down = PointerDownEvent.GetPooled(new UnityEngine.Event { type = EventType.MouseDown, button = button }))
            {
                down.target = title;
                title.SendEvent(down);
            }
        }

        // A folded window's title carries ">" and takes the click, its body hides, a left click on the title unfolds it
        // at once, and the mod's next same ask does not fold it again.
        [Test]
        public void AFoldedWindowsTitleShowsTheMarkAndATitleClickUnfoldsIt()
        {
            Write("foldview", FoldOnceScript, Toml("foldview", ModManifest.CurrentApi));
            var host = Load();
            host.Fire(ModEvent.Update);
            var win = host.Find("foldview").OpenWindows[0];
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new FFXU.Api.Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                var root = views.RootOfForTest(win);
                Assert.That(root, Is.Not.Null);
                Assert.That(root.panel, Is.Not.Null, "the window is in a live panel, so its title can take a click");
                var title = root[0] as Label;
                Assert.That(title, Is.Not.Null, "the window's title label comes first");
                Assert.That(title.ClassListContains("ui-title"), Is.True);
                var body = root[1];
                Assert.That(title.text, Is.EqualTo("> Airship Destinations (9/9)"), "folded: '>' before the title");
                Assert.That(body.style.display.value, Is.EqualTo(DisplayStyle.None), "folded: the body hides");
                Assert.That(title.pickingMode, Is.EqualTo(PickingMode.Position), "a collapsible title takes the click");
                Assert.That(root.pickingMode, Is.EqualTo(PickingMode.Position), "a collapsible window takes the mouse");

                // another button does nothing
                ClickTitle(title, 1);
                Assert.That(win.Collapsed, Is.True, "only the left button folds");
                Assert.That(title.text, Is.EqualTo("> Airship Destinations (9/9)"));

                // the player clicks the title: unfolded on the spot
                ClickTitle(title, 0);
                Assert.That(win.Collapsed, Is.False, "a left click on the title unfolds the window");
                Assert.That(title.text, Is.EqualTo("v Airship Destinations (9/9)"), "open: 'v' before the title");
                Assert.That(body.style.display.value, Is.EqualTo(DisplayStyle.Flex), "open: the body shows");

                // the mod asks for folded again (the same ask as before the click): the click holds
                host.Fire(ModEvent.Update);
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.1, paused: false);
                Assert.That(win.Collapsed, Is.False, "the same ask does not undo the click");
                Assert.That(title.text, Is.EqualTo("v Airship Destinations (9/9)"));
                Assert.That(body.style.display.value, Is.EqualTo(DisplayStyle.Flex));

                // a click folds it again
                ClickTitle(title, 0);
                Assert.That(win.Collapsed, Is.True);
                Assert.That(title.text, Is.EqualTo("> Airship Destinations (9/9)"));
                Assert.That(body.style.display.value, Is.EqualTo(DisplayStyle.None));
            }
        }

        // A plain titled window draws as before: its title takes no click and shows no mark, the window takes no mouse,
        // and a bare window never carries a mark.
        [Test]
        public void APlainWindowTitleTakesNoClickAndShowsNoMark()
        {
            Write("plainview", "ffxu.on('update', function()\n" +
                "  ffxu.ui.window('w', { title = 'Plain', items = { {'text', 'row'} } })\n" +
                "  ffxu.ui.window('b', { title = 'Bare', bare = true, collapsible = true, collapsed = true, items = { {'text', 'x'} } })\n" +
                "end)\n", Toml("plainview", ModManifest.CurrentApi));
            var host = Load();
            host.Fire(ModEvent.Update);
            var m = host.Find("plainview");
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new FFXU.Api.Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                var plain = views.RootOfForTest(m.OpenWindows[0]);
                var plainTitle = plain[0] as Label;
                Assert.That(plainTitle, Is.Not.Null);
                Assert.That(plainTitle.text, Is.EqualTo("Plain"));
                Assert.That(plainTitle.pickingMode, Is.EqualTo(PickingMode.Ignore), "a plain title takes no click");
                Assert.That(plain.pickingMode, Is.EqualTo(PickingMode.Ignore), "a plain window takes no mouse");
                ClickTitle(plainTitle, 0);
                Assert.That(m.OpenWindows[0].Collapsed, Is.False);
                Assert.That(plain[1].style.display.value, Is.EqualTo(DisplayStyle.Flex), "the body stays shown");

                var bareTitle = views.RootOfForTest(m.OpenWindows[1])[0] as Label;
                Assert.That(bareTitle.text, Is.EqualTo("Bare"), "a bare window's title carries no mark");
                Assert.That(bareTitle.pickingMode, Is.EqualTo(PickingMode.Ignore));
            }
        }
    }
}
