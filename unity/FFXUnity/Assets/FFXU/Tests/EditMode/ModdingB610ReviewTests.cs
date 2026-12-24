// FFXU (lane B610, mod-ui-repairs): what review 1 of the lane found, each seen to fail before its fix.
using System;
using System.Collections.Generic;
using System.Linq;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        // ---- M1, m8: windows on one anchor -----------------------------------------------------------------------------

        /// <summary>One mod has 16 windows at most, so more on one anchor takes two mods.</summary>
        [TestCase(16, 1)]
        [TestCase(16, 2)]
        [TestCase(16, 8)]
        public void B610ReviewMoreThanSixteenWindowsOnOneAnchor(int first, int second)
        {
            string Lua(int n, int from) => "for i = 0, " + (n - 1) + " do local k = i + " + from + "\n" +
                "  ffxu.ui.window('w' .. k, { title = 'W' .. k, show = 'always', anchor = 'top_left', x = (k % 6) * 210, y = math.floor(k / 6) * 90, width = 200,\n" +
                "    items = { {'text', 'one'} } })\nend";
            Write("aa", Lua(first, 0), Toml("aa", ModManifest.CurrentApi));
            using var s = B610("bb", Lua(second, first));
            Assert.That(s.Host.Windows.Count, Is.EqualTo(first + second));
            foreach (var w in s.Host.Windows)
            {
                int k = int.Parse(w.Id.Substring(1));
                Rect at = s.Views.RootOfForTest(w).worldBound;
                Assert.That((at.x, at.y), Is.EqualTo((16f + k % 6 * 210, 16f + k / 6 * 90)).Within(0.5f), w.Id + " is where its mod put it");
            }
        }

        [Test]
        public void B610ReviewAWindowBesideTheFirstLeavesASteppedOnesTitleAndCrossOnShow()
        {
            using var s = B610("step", @"
                for i, x in ipairs({ 0, 0, 210 }) do
                  ffxu.ui.window('w' .. i, { title = 'W' .. i, show = 'always', anchor = 'top_left', x = x, width = 200, height = 150, closable = true, items = { {'text', 'one'} } })
                end");
            Rect second = s.Root("w2").worldBound, third = s.Root("w3").worldBound;
            Assert.That(second.x, Is.GreaterThan(40f), "the second stepped off the first, toward the third");
            Assert.That(third.Overlaps(s.Root("w2").Q<Button>("mod-window-close").worldBound), Is.False, "the second's [x] is free: " + second + " " + third);
            Assert.That(third.Overlaps(new Rect(second.x, second.y, second.width, ModWindows.TitleBand)), Is.False, "and its title");
        }

        /// <summary>Windows so low that the second's step takes it off the third's own place: the third still steps past both.</summary>
        [Test]
        public void B610ReviewLowWindowsOnOnePlaceStepPastEachOther()
        {
            using var s = B610("low", @"
                for i = 1, 3 do ffxu.ui.window('w' .. i, { show = 'always', anchor = 'top_left', width = 200, bare = true, items = { {'text', 'one'} } }) end");
            var at = new[] { "w1", "w2", "w3" }.Select(id => s.Root(id).worldBound).ToArray();
            Assert.That(at[0].height, Is.LessThan(40f), "lower than one step");
            Assert.That((at[1].y - at[0].y, at[2].y - at[0].y), Is.EqualTo((40f, 80f)).Within(0.5f));
        }

    }
}
