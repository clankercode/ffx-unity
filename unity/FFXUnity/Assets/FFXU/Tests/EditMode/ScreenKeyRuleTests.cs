// FFXU (lane B569, screen-keys-vs-mods): a key an FFXU screen reads for itself belongs to that screen, as an FFXU
// action's key or a game key does. The owner's report of 2026-12-18: "[T] key doesn't work for grid stats" (a mod's
// pause key had T, and nothing said T was the Sphere Grid's). Three rules over the sources, so a new screen key or a
// new hint cannot go unregistered the way T did.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using FFXU.Runtime;
using Key = UnityEngine.InputSystem.Key;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class ScreenKeyRuleTests
    {
        private static string RuntimeDir => Path.Combine(Application.dataPath, "FFXU", "Runtime");

        /// <summary>Every Runtime source but the developer tools (they capture the keyboard while they are up, and the
        /// bundled mods hold J and K beside them) and the self-tests (they drive the game's own keys).</summary>
        private static IEnumerable<string> Sources()
        {
            foreach (string path in Directory.EnumerateFiles(RuntimeDir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = path.Substring(RuntimeDir.Length + 1).Replace('\\', '/');
                string file = Path.GetFileName(path);
                if (rel.StartsWith("Debug/", StringComparison.Ordinal) || rel.StartsWith("SelfTests/", StringComparison.Ordinal)
                    || file.EndsWith("SelfTest.cs", StringComparison.Ordinal) || file.EndsWith("CensusTest.cs", StringComparison.Ordinal))
                    continue;
                yield return path;
            }
        }

        // A screen's key is refused to a mod with the screen named, and is still the screen's own.
        [Test]
        public void AModCannotTakeAKeyAScreenReadsForItself()
        {
            ModKeys.ClearForTest();
            try
            {
                var prefs = new UserSettings();
                var seen = new HashSet<Key>();
                Assert.That(FfxuKeys.ScreenKeys.Length, Is.GreaterThanOrEqualTo(18), "the Sphere Grid, the menus and the airship list");
                foreach (var screen in FfxuKeys.ScreenKeys)
                {
                    Assert.That(screen.Screen, Is.Not.Empty);
                    Assert.That(screen.Use, Is.Not.Empty);
                    Assert.That(seen.Add(screen.Key), Is.True, screen.Key + " is listed twice");
                    string name = FfxuKeys.KeyName(screen.Key);
                    string? refused = ModKeys.Bind(prefs, "mod-a", "Mod A", "go" + seen.Count, name, "Go");
                    Assert.That(refused, Is.Not.Null, $"{name} is {screen.Screen}'s ({screen.Use}): a mod may not take it");
                    Assert.That(refused, Does.Contain(screen.Screen), "the refusal names the screen");
                    Assert.That(ModKeys.Holder(screen.Key), Is.Null, "nothing was bound");
                    Assert.That(FfxuKeys.ScreenKeyFree(prefs, screen.Key), Is.True, "the screen's own claim is left out for the screen");
                }

                // The report: T and G.
                Assert.That(ModKeys.Bind(prefs, "mod-a", "Mod A", "pause", "T", "Pause"), Is.EqualTo("T is held by FFXU: Sphere Grid (Grid Stats)"));
                Assert.That(ModKeys.Bind(prefs, "mod-a", "Mod A", "fill", "G", "Fill"), Is.EqualTo("G is held by FFXU: Sphere Grid (Auto-fill)"));

                // A key no screen, FFXU action, the game or a modifier uses is still the mod's.
                foreach (string free in new[] { "Y", "L", "Numpad0", "Digit6" })
                    Assert.That(ModKeys.Bind(prefs, "mod-b", "Mod B", "key-" + free, free, "Free"), Is.Null, free + " is free");
                Assert.That(ModKeys.Holder(Key.Y), Is.EqualTo("mod Mod B: Free"), "Y binds (Smarter Autobattle's pause key after P)");
                Assert.That(ModKeys.Holder(Key.L), Is.Not.Null, "L binds (its Step key after O)");
            }
            finally { ModKeys.ClearForTest(); }
        }

        private static readonly Regex RawRead = new(
            @"\.\s*([A-Za-z]\w*)Key\s*\.\s*(?:wasPressedThisFrame|isPressed|wasReleasedThisFrame)\b", RegexOptions.Compiled);

        // `private static readonly Key[] RecentKeys = { Key.Digit1, ... }`: a list a view reads with kb[Keys[i]].
        private static readonly Regex KeyList = new(@"\bKey\s*\[\s*\]\s+\w+\s*=\s*\{([^}]*)\}", RegexOptions.Compiled);
        private static readonly Regex KeyLiteral = new(@"\bKey\s*\.\s*([A-Za-z0-9_]+)", RegexOptions.Compiled);

        /// <summary>The key a Keyboard property names ("t", "numpadPlus", "digit1"); the shorthands for the modifiers
        /// stand for the left key. Null for a name that is not a key.</summary>
        private static Key? Named(string name)
        {
            switch (name)
            {
                case "shift": return Key.LeftShift;
                case "ctrl": return Key.LeftCtrl;
                case "alt": return Key.LeftAlt;
                case "meta":
                case "cmd":
                    return Enum.TryParse(typeof(Key), "LeftMeta", true, out var meta) && Enum.IsDefined(typeof(Key), meta) ? (Key?)meta : null;
                default:
                    return Enum.TryParse(typeof(Key), name, true, out var key) && Enum.IsDefined(typeof(Key), key) ? (Key?)key : null;
            }
        }

        // Every key a screen reads straight from the keyboard is claimed for FFXU with the default bindings, so a
        // mod's bind is refused. A new read of an unclaimed key fails here: add the key to FfxuKeys.ScreenKeys.
        [Test]
        public void EveryKeyAScreenReadsForItselfIsRegisteredInFfxuKeys()
        {
            var prefs = new UserSettings();
            var missing = new List<string>();
            int reads = 0, listed = 0, files = 0;
            void Check(string where, string name)
            {
                if (Named(name) is not { } key)
                {
                    missing.Add($"{where}: '{name}Key' is not a key this rule knows");
                    return;
                }
                if (FfxuKeys.ModConflict(prefs, key) == null)
                    missing.Add($"{where}: {key} is read here but nobody holds it for FFXU (add it to FfxuKeys.ScreenKeys)");
            }
            foreach (string path in Sources())
            {
                files++;
                string rel = path.Substring(RuntimeDir.Length + 1).Replace('\\', '/');
                string[] lines = File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                    foreach (Match m in RawRead.Matches(line))
                    {
                        if (m.Groups[1].Value == "any") continue; // Keyboard.anyKey
                        reads++;
                        Check($"{rel}:{i + 1}", m.Groups[1].Value);
                    }
                    foreach (Match list in KeyList.Matches(line))
                        foreach (Match k in KeyLiteral.Matches(list.Groups[1].Value))
                        {
                            listed++;
                            Check($"{rel}:{i + 1}", k.Groups[1].Value);
                        }
                }
            }
            Assert.That(missing, Is.Empty);
            Assert.That(files, Is.GreaterThan(200), "the scan saw the sources");
            Assert.That(reads, Is.GreaterThan(200), "the raw reads");
            Assert.That(listed, Is.GreaterThanOrEqualTo(12), "the airship list's recent-destination keys");
            TestContext.Out.WriteLine($"screen-key census: {files} files, {reads} raw reads, {listed} listed keys: all claimed");
        }

        private static readonly Regex GridHint = new(@"\[[TG]\]", RegexOptions.Compiled);
        private static readonly Regex GridGate = new(@"\b(?:AutoKeyFree|AutoKeyHint|StatsKeyFree|StatsKeyHint)\s*\(", RegexOptions.Compiled);

        // The Sphere Grid's labels name G and T only while the key is the grid's: every "[G]" or "[T]" the view
        // writes comes from the hint helpers, or sits inside a gate. (Its title and toolbar button kept "[T]" while a
        // mod had T.)
        [Test]
        public void ALabelThatNamesTheGridsKeysComesFromTheGate()
        {
            string path = Path.Combine(RuntimeDir, "UI", "SphereGridView.cs");
            var ungated = new List<string>();
            int gated = 0;
            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                if (!GridHint.IsMatch(line)) continue;
                if (GridGate.IsMatch(line)) gated++;
                else ungated.Add($"{i + 1}: {line.Trim()}");
            }
            Assert.That(ungated, Is.Empty,
                "a [G] or [T] label is written from AutoKeyHint()/StatsKeyHint() or inside AutoKeyFree()/StatsKeyFree(), so it shows only while the key works");
            Assert.That(gated, Is.GreaterThanOrEqualTo(3), "the two hint helpers and the footer's line");
        }
    }
}
