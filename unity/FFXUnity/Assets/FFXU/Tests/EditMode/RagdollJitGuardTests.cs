// FFXU (lane B488, underwater-ragdoll-cost): the ragdolls' methods are compiled before the self-test's cost phase measures.
#nullable enable
using System;
using System.IO;
using System.Reflection;
using FFXU.Runtime.Battle.Ragdolls;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// Lane B488: Mono compiles a method on its first call. In the player the first steps after a body fell asleep put
    /// 64 bytes into a frame of the self-test's cost phase; compiling the ragdolls' methods before the phase took that
    /// away (two runs each way; which object the bytes are was not found). This fails when the cost phase no longer
    /// starts by compiling them (<c>RagdollJit.Prepare</c>), or when the preparation leaves methods out.
    /// </summary>
    public sealed class RagdollJitGuardTests
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        [Test]
        public void TheCostPhaseCompilesTheRagdollsMethodsBeforeItMeasures()
        {
            var source = File.ReadAllText(Path.Combine(Application.dataPath, "FFXU/Runtime/SelfTests/RagdollSelfTest.cs"));
            const string start = "private void StartCostRecorders()";
            int at = source.IndexOf(start, StringComparison.Ordinal);
            Assert.That(at, Is.GreaterThanOrEqualTo(0), "the self-test starts its cost phase's recorders in StartCostRecorders");
            int brace = source.IndexOf('{', at);
            var first = source.Substring(brace + 1, Math.Min(200, source.Length - brace - 1)).TrimStart();
            Assert.That(first.StartsWith("RagdollJit.Prepare();", StringComparison.Ordinal),
                "the first thing the cost phase does is compile the ragdolls' methods (RagdollJit.Prepare)");

            var prepare = typeof(RagdollDirector).Assembly.GetType("FFXU.Runtime.Battle.Ragdolls.RagdollJit")?.GetMethod("Prepare", Any);
            Assert.That(prepare, Is.Not.Null, "FFXU.Runtime.Battle.Ragdolls.RagdollJit.Prepare is there");
            int compiled = (int)prepare!.Invoke(null, null)!;
            int methods = CountRagdollMethods();
            Assert.That(methods, Is.GreaterThan(200), "the ragdolls' types were found");
            Assert.That(compiled, Is.EqualTo(methods), "every method and constructor of the ragdolls' types is compiled");
        }

        // Kept apart from the Invoke above: StaticTablesGuard (B363) flags any one method that both finds constructors
        // by reflection and invokes something, since that pair can re-run a static constructor. This only counts them.
        private static int CountRagdollMethods()
        {
            int methods = 0;
            foreach (var type in typeof(RagdollDirector).Assembly.GetTypes())
            {
                if (type.Namespace != typeof(RagdollDirector).Namespace) continue;
                foreach (var method in type.GetMethods(Any))
                    if (!method.IsAbstract && !method.ContainsGenericParameters) methods++;
                methods += type.GetConstructors(Any).Length;
            }
            return methods;
        }
    }
}
