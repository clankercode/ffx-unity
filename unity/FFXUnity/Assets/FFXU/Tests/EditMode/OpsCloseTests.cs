using System.Reflection;
using FFXU.Runtime.Operations;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>Lane B31: the operations menu's X at its panel's top right.</summary>
    public sealed class OpsCloseTests
    {
        private GameObject _host;

        [TearDown]
        public void TearDown() { if (_host != null) Object.DestroyImmediate(_host); }

        private (OperationsMenu menu, VisualElement root) Built()
        {
            _host = new GameObject("ops-close test");
            var menu = _host.AddComponent<OperationsMenu>(); // Awake does not run in EditMode
            var root = new VisualElement();
            Assert.That(menu.Build(root, null), Is.True);
            return (menu, root);
        }

        /// <summary>A left click as the button's <see cref="Clickable"/> delivers it (no panel in EditMode to dispatch one).</summary>
        private static void Click(Button button)
        {
            var invoke = typeof(Clickable).GetMethod("Invoke", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(EventBase) }, null);
            Assert.That(invoke, Is.Not.Null, "Clickable.Invoke(EventBase)");
            using (var click = ClickEvent.GetPooled())
            {
                click.target = button;
                invoke.Invoke(button.clickable, new object[] { click });
            }
        }

        [Test]
        public void TheXIsInThePanelAtItsTopRight()
        {
            var (menu, root) = Built();
            var x = menu.CloseButton;
            Assert.That(x, Is.Not.Null, "Build makes the X");
            Assert.That(root.Q<Button>("operations-close"), Is.SameAs(x));
            Assert.That(x.ClassListContains("ops-close"), Is.True);
            var panel = root.Q("operations-menu");
            Assert.That(x.parent, Is.SameAs(panel), "inside the panel, not over the world");
            Assert.That(x.focusable, Is.False, "the menu's keys stay the menu's");
            Assert.That(root.Q("operations-rows").Contains(x), Is.False, "away from the rows");
        }

        [Test]
        public void ClickingTheXClosesTheMenu()
        {
            var (menu, root) = Built();
            menu.OpenForTest();
            var layer = root.Q("operations-layer");
            Assert.That(menu.IsOpen, Is.True);
            Assert.That(layer.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Click(menu.CloseButton);
            Assert.That(menu.IsOpen, Is.False, "the click closes it as Esc does");
            Assert.That(layer.style.display.value, Is.EqualTo(DisplayStyle.None), "and hides it");
            Click(menu.CloseButton);
            Assert.That(menu.IsOpen, Is.False, "a second click on a closed menu does nothing");
        }

        [Test]
        public void TheXsStyleHasAHoverLookAndA28PixelHitArea()
        {
            var sheet = Resources.Load<StyleSheet>("pc-menu");
            Assert.That(sheet, Is.Not.Null);
            string uss = System.IO.File.ReadAllText(System.IO.Path.Combine(Application.dataPath, "FFXU/Runtime/UI/Resources/pc-menu.uss"));
            var size = System.Text.RegularExpressions.Regex.Match(uss, @"\.ops-close \{[^}]*width: (\d+)px; height: (\d+)px;");
            Assert.That(size.Success, Is.True, ".ops-close has a width and height");
            Assert.That(int.Parse(size.Groups[1].Value), Is.GreaterThanOrEqualTo(28));
            Assert.That(int.Parse(size.Groups[2].Value), Is.GreaterThanOrEqualTo(28));
            Assert.That(uss, Does.Contain(".ops-close:hover {"), "a hover look");
        }
    }
}
