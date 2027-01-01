// FFXU (lane B569, screen-keys-vs-mods): a key an FFXU screen reads for itself belongs to that screen, as an FFXU
// action's key or a game key does. The owner's report of 2026-12-18: "[T] key doesn't work for grid stats" (a mod's
// pause key had T, and nothing said T was the Sphere Grid's). Three rules over the sources, so a new screen key or a
// new hint cannot go unregistered the way T did.
// Review: the first rule was checked with the bindings as shipped only, which let a screen key pass because some
// rebindable action happens to sit on it (Tab was Camera lock's default before it was the menus' Toggle). The table
// is now checked against what the screens read, both ways, with every rebindable holder moved off its default.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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

        /// <summary>
        /// Settings in which nothing rebindable sits where it was shipped: every FFXU action that can be rebound is on
        /// a key no screen reads, and no game action has a key. What still holds a key here is held under any
        /// settings: a reserved key, a modifier, one of the game's own PC keys (A, Home, ...) or a screen's own
        /// claim (<see cref="FfxuKeys.ScreenKeys"/>). A screen key that is the screen's only because a default sits on
        /// it has no holder left here.
        /// </summary>
        private static UserSettings MovedPrefs()
        {
            var prefs = new UserSettings();
            // Keys nobody holds as shipped: no FFXU action, no game key, no modifier, reserved key or screen. The
            // rebindable actions move onto these, one each (saved the way a rebind is: the Input System's own name).
            var spare = new List<Key>();
            foreach (Key key in Enum.GetValues(typeof(Key)))
                if (key != Key.None && FfxuKeys.ModConflict(prefs, key) == null)
                    spare.Add(key);
            var moved = new List<FfxuKeyBinding>();
            var placed = new List<(FfxuAction Action, Key Key)>();
            foreach (var info in FfxuKeys.Table)
            {
                if (!info.Rebindable) continue;
                Assert.That(spare.Count, Is.GreaterThan(moved.Count), "a spare key for " + info.Id);
                Key key = spare[moved.Count];
                moved.Add(new FfxuKeyBinding { Id = info.Id, Key = key.ToString() });
                placed.Add((info.Action, key));
            }
            var game = new int[256];
            var shipped = new UserSettings();
            foreach (var (action, _) in GameInput.KeyActions) game[GameInput.ControlOf(shipped, action, false)] = -1; // unbound
            prefs.Keys = game;
            prefs.FfxuKeyBindings = moved.ToArray();
            foreach (var (action, key) in placed)
                Assert.That(FfxuKeys.KeyOf(prefs, action), Is.EqualTo(key), action + " sits on its spare key");
            TestContext.Out.WriteLine($"moved prefs: {moved.Count} rebindable actions on spare keys, {spare.Count} to choose from");
            return prefs;
        }

        // A screen's key is refused to a mod with the screen named, and is still the screen's own.
        [Test]
        public void AModCannotTakeAKeyAScreenReadsForItself()
        {
            ModKeys.ClearForTest();
            try
            {
                var prefs = new UserSettings();
                var moved = MovedPrefs();
                var seen = new HashSet<Key>();
                Assert.That(FfxuKeys.ScreenKeys.Length, Is.GreaterThanOrEqualTo(32), "the Sphere Grid, the menus, the Status page and the airship list");
                foreach (var screen in FfxuKeys.ScreenKeys)
                {
                    Assert.That(screen.Screen, Is.Not.Empty);
                    Assert.That(screen.Use, Is.Not.Empty);
                    Assert.That(seen.Add(screen.Key), Is.True, screen.Key + " is listed twice");
                    string name = FfxuKeys.KeyName(screen.Key);
                    string own = $"{name} is held by FFXU: {screen.Screen} ({screen.Use})";
                    // with the bindings as shipped: refused, whoever holds it (the screen, or an action sharing its key)
                    string? refused = ModKeys.Bind(prefs, "mod-a", "Mod A", "go" + seen.Count, name, "Go");
                    Assert.That(refused, Is.Not.Null, $"{name} is {screen.Screen}'s ({screen.Use}): a mod may not take it");
                    Assert.That(ModKeys.Holder(screen.Key), Is.Null, "nothing was bound");
                    // the screen's own claim is left out for the screen: the key is the screen's unless another holder
                    // sits on it too (as Camera lock does on Tab as shipped)
                    Assert.That(FfxuKeys.ScreenKeyFree(prefs, screen.Key),
                        Is.EqualTo(FfxuKeys.ModConflict(prefs, screen.Key) == FfxuKeys.ScreenHolder(screen.Key)),
                        name + " is the screen's own unless another holder sits on it too");
                    // once nobody else sits on it (the player moved that action): the screen is the one named
                    string? ownRefused = ModKeys.Bind(moved, "mod-a", "Mod A", "own" + seen.Count, name, "Go");
                    Assert.That(ownRefused, Is.EqualTo(own), "the refusal names the screen, whichever holder the default bindings put first");
                    Assert.That(ModKeys.Holder(screen.Key), Is.Null, "nothing was bound with the moved bindings either");
                    Assert.That(FfxuKeys.ScreenKeyFree(moved, screen.Key), Is.True);
                }

                // The report: T and G.
                Assert.That(ModKeys.Bind(prefs, "mod-a", "Mod A", "pause", "T", "Pause"), Is.EqualTo("T is held by FFXU: Sphere Grid (Grid Stats)"));
                Assert.That(ModKeys.Bind(prefs, "mod-a", "Mod A", "fill", "G", "Fill"), Is.EqualTo("G is held by FFXU: Sphere Grid (Auto-fill)"));

                // Keys that were a screen's only while a default sat on them (the review): each is refused once that
                // default is moved, and the screen is named.
                Assert.That(FfxuKeys.ModConflict(prefs, Key.Tab), Does.StartWith("FFXU: Camera lock"), "as shipped, Camera lock has Tab");
                Assert.That(FfxuKeys.ModConflict(moved, Key.Tab), Is.EqualTo("FFXU: FFXU menus (Toggle)"));
                Assert.That(FfxuKeys.ModConflict(moved, Key.R), Is.EqualTo("FFXU: Status page (Rename)"));
                Assert.That(FfxuKeys.ModConflict(moved, Key.PageUp), Is.EqualTo("FFXU: FFXU menus (page up)"));
                Assert.That(FfxuKeys.ModConflict(moved, Key.PageDown), Is.EqualTo("FFXU: FFXU menus (page down)"));
                Assert.That(FfxuKeys.ModConflict(moved, Key.V), Is.EqualTo("FFXU: Airship list (Switch)"));
                Assert.That(FfxuKeys.ModConflict(moved, Key.C), Is.EqualTo("FFXU: FFXU menus (Confirm)"));
                Assert.That(FfxuKeys.ModConflict(moved, Key.X), Is.EqualTo("FFXU: FFXU menus (Cancel)"));

                // A key no screen, FFXU action, the game or a modifier uses is still the mod's.
                foreach (string free in new[] { "Y", "L", "Numpad0", "Digit6" })
                    Assert.That(ModKeys.Bind(prefs, "mod-b", "Mod B", "key-" + free, free, "Free"), Is.Null, free + " is free");
                Assert.That(ModKeys.Holder(Key.Y), Is.EqualTo("mod Mod B: Free"), "Y binds (Smarter Autobattle's pause key after P)");
                Assert.That(ModKeys.Holder(Key.L), Is.Not.Null, "L binds (its Step key after O)");
                // P, the mod's first choice, is FFXU's as shipped; what its later choices get on a typical settings file
                // (every bundled mod on, FFXU's pause key moved) is ModdingTests.B569PauseAndStepEachGetAKey...
            }
            finally { ModKeys.ClearForTest(); }
        }

        private static readonly Regex RawRead = new(
            @"\.\s*([A-Za-z]\w*)Key\s*\.\s*(?:wasPressedThisFrame|isPressed|wasReleasedThisFrame|ReadValue)\b", RegexOptions.Compiled);
        /// <summary><c>kb[Key.T].wasPressedThisFrame</c>: the same read through the indexer.</summary>
        private static readonly Regex IndexedRead = new(@"\[\s*Key\s*\.\s*([A-Za-z0-9_]+)\s*\]", RegexOptions.Compiled);

        // `private static readonly Key[] RecentKeys = { Key.Digit1, ... }`: a list a view reads with kb[Keys[i]].
        private static readonly Regex KeyList = new(@"\bKey\s*\[\s*\]\s+\w+\s*=\s*\{([^}]*)\}", RegexOptions.Compiled);
        private static readonly Regex KeyLiteral = new(@"\bKey\s*\.\s*([A-Za-z0-9_]+)", RegexOptions.Compiled);

        /// <summary>A method's, constructor's or local function's declaration line: its modifiers (at least one), then
        /// its return type, if it has one, and its name. A call in a body has no modifiers, so it does not match;
        /// <c>new</c> is not a modifier here, so <c>new Foo(</c> does not either.</summary>
        private static readonly Regex Declaration = new(
            @"^\s+(?:(?:public|internal|private|protected|static|override|sealed|async|partial|virtual|unsafe|extern)\s+)+[\w<>\[\],\.\?\s]*?\s*(?!(?:return|await|throw|yield|if|else|while|for|foreach|switch|using|catch|lock|new|do|fixed)\b)([A-Za-z_]\w*)\s*\(",
            RegexOptions.Compiled);

        /// <summary>
        /// A read that only asks whether the player did something (so an automatic walk gives way): the key is not
        /// the screen's there. Every other read of the same key is still counted; the census fails on a key that is
        /// read nowhere else (all but one are).
        /// </summary>
        private static bool ActivityCheck(string method) =>
            method.StartsWith("PlayerActed", StringComparison.Ordinal) || method.StartsWith("PlayerPressed", StringComparison.Ordinal);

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

        // Every key a screen reads straight from the keyboard is refused to a mod under any bindings, and every key
        // refused as a screen's is one a screen reads. A read of a key nobody holds once the rebindable defaults are
        // moved fails here: add the key to FfxuKeys.ScreenKeys. So does an entry no view reads: take it out.
        [Test]
        public void EveryKeyAScreenReadsForItselfIsRegisteredInFfxuKeys()
        {
            var moved = MovedPrefs();
            var missing = new List<string>();
            var read = new HashSet<Key>();
            var activityRead = new HashSet<(string, Key)>();
            int reads = 0, activityReads = 0, listed = 0, files = 0;
            void Check(string where, string file, string name, bool activity)
            {
                if (Named(name) is not { } key)
                {
                    missing.Add($"{where}: '{name}Key' is not a key this rule knows");
                    return;
                }
                if (activity)
                {
                    // <see cref="ActivityCheck"/>: counted apart, so a key read nowhere else is still seen
                    activityReads++;
                    activityRead.Add((file, key));
                    return;
                }
                read.Add(key);
                reads++;
                if (FfxuKeys.ModConflict(moved, key) == null)
                    missing.Add($"{where}: {key} is read here but nobody holds it for FFXU once the default bindings move (add it to FfxuKeys.ScreenKeys)");
            }
            foreach (string path in Sources())
            {
                files++;
                string rel = path.Substring(RuntimeDir.Length + 1).Replace('\\', '/');
                string[] lines = File.ReadAllLines(path);
                // every read this looks for has the word in it (tKey, Key.T, Key[])
                if (!Array.Exists(lines, l => l.IndexOf("Key", StringComparison.Ordinal) >= 0)) continue;
                // The enclosing method is the last declaration at or above the line: carried down in one pass (a
                // search back from every line was quadratic and ran past the 180 s timeout on a loaded box).
                string method = "";
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    // (a field's line has no bracket to end the match at, and was tried every way first)
                    if (line.IndexOf('(') >= 0 && Declaration.Match(line) is { Success: true } declaration) method = declaration.Groups[1].Value;
                    if (line.IndexOf("Key", StringComparison.Ordinal) < 0) continue;
                    if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                    bool activity = ActivityCheck(method);
                    string code = line.Contains("//") ? line.Substring(0, line.IndexOf("//", StringComparison.Ordinal)) : line;
                    string where = $"{rel}:{i + 1}";
                    foreach (Match m in RawRead.Matches(code))
                    {
                        if (m.Groups[1].Value == "any") continue; // Keyboard.anyKey
                        Check(where, rel, m.Groups[1].Value, activity);
                    }
                    foreach (Match m in IndexedRead.Matches(code))
                        Check(where, rel, m.Groups[1].Value, activity);
                    foreach (Match list in KeyList.Matches(code))
                        foreach (Match k in KeyLiteral.Matches(list.Groups[1].Value))
                        {
                            listed++;
                            Check(where, rel, k.Groups[1].Value, activity);
                        }
                }
            }
            // A key an activity check reads is also read for what it does, or is N (the battle results' check). A new
            // key read only in such a check fails here: it is a screen's, and belongs in FfxuKeys.ScreenKeys.
            foreach (var (file, key) in activityRead.OrderBy(r => r.Item1).ThenBy(r => r.Item2))
                if (key != Key.N && !read.Contains(key))
                    missing.Add($"{file}: {key} is read only in an activity check (a PlayerActed/PlayerPressed method): add it to FfxuKeys.ScreenKeys");
            Assert.That(activityRead.Contains(("UI/BattleEndView.cs", Key.N)), Is.True,
                "N is read in the battle results' PlayerActedThisFrame: the one key the exemption is for is still there");
            foreach (var screen in FfxuKeys.ScreenKeys)
                if (!read.Contains(screen.Key))
                    missing.Add($"FfxuKeys.ScreenKeys: {screen.Key} is claimed for {screen.Screen} ({screen.Use}) but no screen reads it: take the entry out");
            Assert.That(missing, Is.Empty);
            Assert.That(files, Is.GreaterThan(200), "the scan saw the sources");
            Assert.That(reads, Is.GreaterThan(150), "the raw reads outside the activity checks");
            Assert.That(reads + activityReads, Is.GreaterThan(250), "the raw reads");
            Assert.That(listed, Is.GreaterThanOrEqualTo(12), "the airship list's recent-destination keys");
            Assert.That(FfxuKeys.ScreenKeys.Length, Is.GreaterThanOrEqualTo(32));
            TestContext.Out.WriteLine(
                $"screen-key census: {files} files, {reads} raw reads (+{activityReads} in activity checks), {listed} listed keys, {FfxuKeys.ScreenKeys.Length} claimed: read = claimed");
        }

        private static readonly Regex GridHint = new(@"\[[TG]\]", RegexOptions.Compiled);
        private static readonly Regex GridGate = new(@"\b(?:AutoKeyFree|AutoKeyHint|StatsKeyFree|StatsKeyHint)\s*\(", RegexOptions.Compiled);
        private static readonly Regex HintLiteral = new(@"^private static string (Auto|Stats)KeyHint\(\) => \1KeyFree\(\) \? "" \[[GT]\]"" : """";$",
            RegexOptions.Compiled);

        // The Sphere Grid's labels name G and T only while the key is the grid's: every "[G]" or "[T]" the view
        // writes comes from the hint helpers, or sits inside a gate. (Its title and toolbar button kept "[T]" while a
        // mod had T.) The helpers themselves ask the gate: the two literals are written nowhere else in the view, so a
        // helper that stopped asking (AutoKeyHint() => " [G]") fails here as well as in the labels' test.
        [Test]
        public void ALabelThatNamesTheGridsKeysComesFromTheGate()
        {
            string path = Path.Combine(RuntimeDir, "UI", "SphereGridView.cs");
            var ungated = new List<string>();
            var helpers = new List<(int Line, string Text)>();
            int gated = 0;
            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                if (GridHint.IsMatch(line))
                {
                    if (GridGate.IsMatch(line)) gated++;
                    else ungated.Add($"{i + 1}: {line.Trim()}");
                }
                if (line.Contains("\" [G]\"", StringComparison.Ordinal) || line.Contains("\" [T]\"", StringComparison.Ordinal))
                    helpers.Add((i + 1, line.Trim()));
            }
            Assert.That(ungated, Is.Empty,
                "a [G] or [T] label is written from AutoKeyHint()/StatsKeyHint() or inside AutoKeyFree()/StatsKeyFree(), so it shows only while the key works");
            Assert.That(gated, Is.GreaterThanOrEqualTo(3), "the two hint helpers and the footer's line");
            Assert.That(helpers.Count, Is.EqualTo(2), "the two hint literals are each written once");
            foreach (var (line, text) in helpers)
                Assert.That(HintLiteral.IsMatch(text), Is.True,
                    $"SphereGridView.cs:{line}: a hint helper asks its gate (\" [G]\" and \" [T]\" are written only by AutoKeyHint() and StatsKeyHint())");
            TestContext.Out.WriteLine("grid hint helpers: " + string.Join(" | ", helpers.Select(h => $"{h.Line}: {h.Text}")));
        }
    }
}
