// FFXU (lane B488, underwater-ragdoll-cost): no string literal in the methods a step first runs once a body sleeps.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B488: Unity's Mono makes a method's string literals when it first compiles the method, on the thread that
    /// first calls it. <c>RagdollRig.Roused</c> is first called in the steps after a body fell asleep, which in the
    /// self-test's cost phase put 64 bytes (its "woken by a touch") into that frame. This reads the bodies of the
    /// sleep-and-wake methods the step loop calls and fails on a string literal in any of them (a message goes into a
    /// static readonly field, made once when its type loads). It is a lexical rule: a literal in a method these call is
    /// not seen.
    /// </summary>
    public sealed class RagdollStepLiteralGuardTests
    {
        // (file under Assets/FFXU/Runtime, method): the methods of a step that first run, or first run for a sleeping
        // body, after one fell asleep
        private static readonly (string File, string Method)[] Watched =
        {
            ("Battle/Ragdolls/RagdollRig.cs", "Sleep"), ("Battle/Ragdolls/RagdollRig.cs", "Rouse"), ("Battle/Ragdolls/RagdollRig.cs", "Roused"),
            ("Battle/Ragdolls/RagdollSway.cs", "Advance"), ("Battle/Ragdolls/RagdollSway.cs", "Place"),
            ("Battle/Ragdolls/RagdollDirector.cs", "Rest"), ("Battle/Ragdolls/RagdollDirector.cs", "Stirred"),
            ("Battle/Ragdolls/RagdollDirector.cs", "SteppedBody"),
            ("Battle/Ragdolls/RagdollRig.cs", "Swayed"), ("Battle/Ragdolls/RagdollRig.cs", "Within"), ("Battle/Ragdolls/RagdollRig.cs", "RootHeld"),
        };

        /// <summary>
        /// The source with its comments and its string and char literals blanked (the same length, its newlines kept), and
        /// where in the source each string literal begins.
        /// </summary>
        private static (string Code, List<int> Literals) Blanked(string source)
        {
            var text = new StringBuilder(source.Length);
            var literals = new List<int>();
            int i = 0;
            while (i < source.Length)
            {
                char c = source[i];
                int start = i;
                if (c == '/' && i + 1 < source.Length && source[i + 1] == '/') { while (i < source.Length && source[i] != '\n') i++; }
                else if (c == '/' && i + 1 < source.Length && source[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                    i = Math.Min(source.Length, i + 2);
                }
                else if (c == '"')
                {
                    literals.Add(start);
                    for (i++; i < source.Length && source[i] != '"'; i++) if (source[i] == '\\') i++;
                    i++;
                }
                else if (c == '\'')
                {
                    for (i++; i < source.Length && source[i] != '\''; i++) if (source[i] == '\\') i++;
                    i++;
                }
                else { text.Append(c); i++; continue; }
                text.Append(' ', i - start);
            }
            return (text.ToString(), literals);
        }

        private static int LineOf(string code, int at)
        {
            int line = 1;
            for (int i = 0; i < at; i++) if (code[i] == '\n') line++;
            return line;
        }

        [Test]
        public void TheSleepAndWakeMethodsHoldNoStringLiteral()
        {
            string runtimeRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime"));
            var sources = new Dictionary<string, (string Text, string Code, List<int> Literals)>(StringComparer.Ordinal);
            var hits = new List<string>();
            foreach (var (file, method) in Watched)
            {
                if (!sources.TryGetValue(file, out var source))
                {
                    string path = Path.Combine(runtimeRoot, file);
                    Assert.That(File.Exists(path), Is.True, path);
                    string text = File.ReadAllText(path);
                    var (code, literals) = Blanked(text);
                    source = (text, code, literals);
                    sources[file] = source;
                }
                // its definition: modifiers and a type, the name, its parameters, then a block (a call, an abstract or an
                // expression body does not match)
                var definition = new Regex(@"(?m)^[ \t]*(?:[\w<>\[\],.?]+\s+)*" + Regex.Escape(method) + @"\s*\([^;{}]*\)\s*(?:where\s[^{;]*)?\{");
                Match m = definition.Match(source.Code);
                Assert.That(m.Success, Is.True, $"{file}: {method} is defined there with a block body (else this guard is re-pointed)");
                int to = m.Index + m.Length, depth = 1;
                for (; to < source.Code.Length && depth > 0; to++)
                {
                    if (source.Code[to] == '{') depth++;
                    else if (source.Code[to] == '}') depth--;
                }
                foreach (int at in source.Literals)
                    if (at > m.Index && at < to)
                        hits.Add($"{file} {method} (from line {LineOf(source.Code, m.Index)}), line {LineOf(source.Code, at)}: "
                            + source.Text.Substring(at, Math.Min(40, source.Text.Length - at)).Replace("\n", " "));
            }
            Assert.That(hits, Is.Empty, "Mono makes a method's string literals when it first compiles the method, in the frame that first calls it: "
                + "the message of a sleep-or-wake method goes into a static readonly field");
        }
    }
}
