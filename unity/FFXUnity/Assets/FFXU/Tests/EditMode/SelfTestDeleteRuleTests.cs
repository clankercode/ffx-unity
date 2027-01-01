// FFXU (lane audit-bugfixes): a self-test deletes only its own folders. 13 of them deleted the pictures folder a
// `--*-shots` flag named, with everything in it: `--save-editor-shots=documents` was the player's saves.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>
    /// Reads the text of every self-test under <c>Runtime/</c> (a file in <c>SelfTests/</c>, or one that ends the run
    /// through <c>SelfTestExit</c>). What it deletes recursively must be <c>Path.Combine(Paths.Data, "selftest-...")</c>,
    /// written in the call, in the <c>foreach</c> list around it or in every value the name is given. Anything else (a
    /// command-line path, a parameter, a name this cannot follow) fails.
    /// </summary>
    public sealed class SelfTestDeleteRuleTests
    {
        private static readonly Regex Delete = new(@"\bDirectory\s*\.\s*Delete\s*\(", RegexOptions.Compiled);
        private static readonly Regex InfoDelete = new(@"(?<!\bDirectory\s*)\.\s*Delete\s*\(\s*(?:recursive\s*:\s*)?true\s*\)", RegexOptions.Compiled);
        private static readonly Regex OwnFolder = new(
            @"^Path\s*\.\s*Combine\s*\(\s*Paths\s*\.\s*Data\s*,\s*""selftest-[A-Za-z0-9-]+""\s*\)$", RegexOptions.Compiled);
        private static readonly Regex Name = new(@"^(?:\w+\s*\.\s*)?(\w+)$", RegexOptions.Compiled);
        private static readonly Regex NewArray = new(@"^new\s*(?:string\s*)?\[\s*\]\s*\{(.*)\}$", RegexOptions.Compiled | RegexOptions.Singleline);
        private static readonly Regex Member = new(@"^\s*(?:public|private|internal|protected)\b", RegexOptions.Compiled | RegexOptions.Multiline);

        [Test]
        public void ASelfTestDeletesOnlyFoldersOfItsOwnName()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime"));
            var found = new List<string>();
            int deletes = 0;
            foreach (string file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                string source = File.ReadAllText(file);
                if (!rel.StartsWith("SelfTests/", StringComparison.Ordinal) && !source.Contains("SelfTestExit")) continue;
                string code = WithoutComments(source);
                if (!rel.StartsWith("SelfTests/", StringComparison.Ordinal) && !code.Contains("SelfTestExit.")) continue;
                deletes += Delete.Matches(code).Count;
                found.AddRange(Violations(code).Select(what => rel + ": " + what));
                // the native side deletes the editor mod's folder, which --mods-dir can name
                if (code.Contains("RevertWholeMod(") && !code.Contains("SelfTestEditorMod.NotOurs("))
                    found.Add(rel + ": RevertWholeMod() without asking SelfTestEditorMod.NotOurs first");
            }
            Assert.That(deletes, Is.GreaterThan(20), "the scan still reads the self-tests that delete their folders");
            Assert.That(found, Is.Empty, "a self-test deletes a folder that is not Path.Combine(Paths.Data, \"selftest-...\"); a "
                + "pictures folder is created when missing and its files overwritten, never deleted:\n" + string.Join("\n", found));
        }

        [TestCase("foreach (var dir in new[] { _mods, _shots }) if (Directory.Exists(dir)) Directory.Delete(dir, true);", 1, TestName = "APicturesFolderInTheList")]
        [TestCase("foreach (var dir in new[] { _mods, Path.Combine(Paths.Data, \"selftest-a-stores\") }) Directory.Delete(dir, true);", 0, TestName = "ItsOwnFolders")]
        [TestCase("Directory.Delete(_shots, recursive: true);", 1, TestName = "TheFieldItself")]
        [TestCase("Directory.Delete(test._mods, true);", 0, TestName = "ItsOwnFieldThroughTheInstance")]
        [TestCase("string dir = GameSettings.Arg(\"a-shots\"); Directory.Delete(dir, true);", 1, TestName = "ALocalFromTheCommandLine")]
        [TestCase("string dir = Path.Combine(Paths.Data, \"selftest-a\"); if (x) dir = other; Directory.Delete(dir, true);", 1, TestName = "ALocalGivenAnotherValue")]
        [TestCase("Directory.Delete(Path.Combine(Paths.Data, \"documents\"), true);", 1, TestName = "AFixedNameThatIsNotATests")]
        [TestCase("Directory.Delete(Path.Combine(Paths.Data, \"selftest-a/../documents\"), true);", 1, TestName = "AWayOutOfItsFolder")]
        [TestCase("Directory.Delete(given, true);", 1, TestName = "AParameter")]
        [TestCase("new DirectoryInfo(_shots).Delete(true);", 1, TestName = "ADirectoryInfo")]
        [TestCase("Directory.Delete(_shots); Directory.Delete(_shots, false);", 0, TestName = "AnEmptyFolderOnly")]
        [TestCase("// Directory.Delete(_shots, true);", 0, TestName = "AComment")]
        public void TheScanTellsThemApart(string body, int violations)
        {
            string code = "private string _mods = \"\", _shots = \"\";\n"
                + "private static void Install()\n{\n test._mods = Path.Combine(Paths.Data, \"selftest-a-mods\");\n"
                + " test._shots = Path.IsPathRooted(shots) ? shots : Path.Combine(Paths.Data, shots);\n string given = Path.Combine(Paths.Data, \"selftest-b\");\n}\n"
                + "private void Prepare(string given)\n{\n" + body + "\n}\n";
            Assert.That(Violations(WithoutComments(code)).Count, Is.EqualTo(violations));
        }

        [Test]
        public void ACheckLeavesSomeoneElsesEditorModAlone()
        {
            string folder = Path.Combine(FFXU.Runtime.Paths.Data, "mods", "ffxu-editor");
            Assert.That(FFXU.Runtime.DebugTools.SelfTestEditorMod.NotOurs(folder), Is.Null, "none there");
            Directory.CreateDirectory(folder);
            Assert.That(FFXU.Runtime.DebugTools.SelfTestEditorMod.NotOurs(folder), Does.Contain(folder), "someone's");
            FFXU.Runtime.DebugTools.SelfTestEditorMod.Claim(folder);
            Assert.That(FFXU.Runtime.DebugTools.SelfTestEditorMod.NotOurs(folder), Is.Null, "a check's own, which its next run may revert");
        }

        private static List<string> Violations(string code)
        {
            var found = new List<string>();
            foreach (Match match in InfoDelete.Matches(code)) found.Add(match.Value.Trim() + " on something other than Directory");
            foreach (Match match in Delete.Matches(code))
            {
                var args = Split(code, match.Index + match.Length);
                if (args.Count < 2 || args[1] == "false" || Regex.IsMatch(args[1], @"^recursive\s*:\s*false$")) continue;
                if (!Own(code, args[0], match.Index, 0)) found.Add("Directory.Delete(" + string.Join(", ", args) + ")");
            }
            return found;
        }

        /// <summary>Whether <paramref name="value"/>, read at <paramref name="at"/>, can only be the test's own folders.</summary>
        private static bool Own(string code, string value, int at, int depth)
        {
            if (OwnFolder.IsMatch(value)) return true;
            if (depth > 4) return false;
            if (NewArray.Match(value) is { Success: true } list)
                return Split(list.Groups[1].Value, 0).All(item => Own(code, item, at, depth + 1));
            if (Name.Match(value) is not { Success: true } named) return false;
            // A field (`_name`) is given its value anywhere in the file; a local only between its member's start and here.
            string name = named.Groups[1].Value;
            bool field = name[0] == '_';
            int from = 0, to = field ? code.Length : at;
            if (!field)
                foreach (Match member in Member.Matches(code)) { if (member.Index >= at) break; from = member.Index; }
            var values = new List<string>();
            foreach (Match given in Regex.Matches(code, @"\b" + name + @"\s*=(?![=>])|\bforeach\s*\(\s*\w+\s+" + name + @"\s+in\b"))
                if (given.Index >= from && given.Index < to) values.Add(Split(code, given.Index + given.Length)[0]);
            values.RemoveAll(text => field && text == "\"\""); // the field's empty start
            return values.Count > 0 && values.All(text => Own(code, text, at, depth + 1));
        }

        /// <summary>The comma-separated expressions from <paramref name="at"/> to the bracket or <c>;</c> that ends them.</summary>
        private static List<string> Split(string code, int at)
        {
            var parts = new List<string>();
            int depth = 0, start = at, i = at;
            for (; i < code.Length; i++)
            {
                char c = code[i];
                if (c == '"') { for (i++; i < code.Length && code[i] != '"'; i++) if (code[i] == '\\') i++; continue; }
                if (c is '(' or '[' or '{') depth++;
                else if (c is ')' or ']' or '}') { if (depth-- == 0) break; }
                else if (c == ';' && depth == 0) break;
                else if (c == ',' && depth == 0) { parts.Add(code.Substring(start, i - start).Trim()); start = i + 1; }
            }
            parts.Add(code.Substring(start, Math.Min(i, code.Length) - start).Trim());
            return parts;
        }

        private static string WithoutComments(string code) =>
            Regex.Replace(code, @"(""(?:\\.|[^""\\\n])*"")|//[^\n]*|/\*.*?\*/", match => match.Groups[1].Value, RegexOptions.Singleline);
    }
}
