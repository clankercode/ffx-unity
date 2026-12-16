// FFXU (lane B363, editmode-corruption): no EditMode test may swap or change GameInput's static tables.
//
// Release 185's full EditMode run hung, segfaulted and aborted because ResumeControlTests re-ran GameInput's static
// constructor (Type.TypeInitializer.Invoke). That gives every `static readonly` field a new array, but Mono's JIT has
// already baked the old arrays' addresses into every method compiled before; the old arrays are garbage, collected and
// their memory reused, so those methods then read other objects' bytes (KeyActions[i].Action came back -1: the Controls
// page's binding rows hung and threw) and write into them (GameInput.Poll's PressesSent[i]++ and WithholdPending[]),
// corrupting the editor's heap. This guard catches the whole class at the test that does it, and the census below keeps
// any test or runtime code from re-running a static constructor again.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>
    /// Per-test check (from <see cref="RealDataIsolation"/>) that GameInput's <c>static readonly</c> arrays are still the
    /// same objects, and that its fixed tables (the Controls page's actions, the pad bits and names) hold the values
    /// they started with. The arrays that hold run-time counts (<c>PressesSent</c>, <c>WithholdPending</c>,
    /// <c>QuietTapsFed</c>) are checked for identity only.
    /// </summary>
    internal static class StaticTablesGuard
    {
        private sealed class Watched
        {
            internal FieldInfo Field = null!;
            internal object Array = null!;
            internal object[]? Contents; // null: identity only
        }

        // QuietTapsFed: lane B476's count of the walk's quiet taps fed (a run-time count like PressesSent)
        private static readonly string[] Counters = { "PressesSent", "WithholdPending", "QuietTapsFed" };
        private static List<Watched>? _watched;

        private static List<Watched> Snapshot()
        {
            var list = new List<Watched>();
            foreach (var f in typeof(GameInput).GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (!f.IsInitOnly || !f.FieldType.IsArray) continue;
                var value = f.GetValue(null);
                if (value is not Array array) continue;
                list.Add(new Watched
                {
                    Field = f,
                    Array = array,
                    Contents = Counters.Contains(f.Name) ? null : array.Cast<object>().ToArray(),
                });
            }
            return list;
        }

        /// <summary>The fields watched (for the guard's own test).</summary>
        internal static IReadOnlyList<string> WatchedNames => (_watched ??= Snapshot()).Select(w => w.Field.Name).ToList();

        /// <summary>For the guard's own test: the watched contents of <paramref name="name"/> (null: identity only).</summary>
        internal static object[]? WatchedContents(string name) => (_watched ??= Snapshot()).FirstOrDefault(w => w.Field.Name == name)?.Contents;

        /// <summary>Takes the first snapshot (once per domain), before any test can have changed a table.</summary>
        internal static void Arm() => _watched ??= Snapshot();

        /// <summary>
        /// What changed since the snapshot, or null. A changed snapshot is taken again, so only the test that changed it
        /// fails (every later test would otherwise fail too).
        /// </summary>
        internal static string? Check()
        {
            var watched = _watched ??= Snapshot();
            var problems = new List<string>();
            foreach (var w in watched)
            {
                var now = w.Field.GetValue(null);
                if (!ReferenceEquals(now, w.Array))
                {
                    problems.Add($"GameInput.{w.Field.Name} is a new array: a static constructor ran again (JIT code still uses the old, freed one)");
                    continue;
                }
                if (w.Contents == null) continue;
                var array = (Array)now!;
                for (int i = 0; i < w.Contents.Length; i++)
                {
                    var value = array.GetValue(i);
                    if (!Equals(value, w.Contents[i]))
                    {
                        problems.Add($"GameInput.{w.Field.Name}[{i}] is {value}, was {w.Contents[i]}");
                        break;
                    }
                }
            }
            if (problems.Count == 0) return null;
            _watched = Snapshot();
            return "a test changed GameInput's static tables: " + string.Join("; ", problems);
        }

        /// <summary>Sets <see cref="_watched"/> again (the guard's own test plants a change and must leave no trace).</summary>
        internal static void Rearm() => _watched = Snapshot();
    }

    /// <summary>A small IL reader: the methods each method calls (for census tests over whole assemblies).</summary>
    internal static class IlCalls
    {
        private static Dictionary<short, OpCode>? _codes;

        private static Dictionary<short, OpCode> Codes()
        {
            if (_codes != null) return _codes;
            var codes = new Dictionary<short, OpCode>();
            foreach (var f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                if (f.GetValue(null) is OpCode op) codes[op.Value] = op;
            return _codes = codes;
        }

        internal static IEnumerable<MethodBase> CallsIn(MethodBase method)
        {
            var codes = Codes();
            byte[]? il;
            try { il = method.GetMethodBody()?.GetILAsByteArray(); }
            catch (Exception) { yield break; }
            if (il == null) yield break;
            var typeArgs = method.DeclaringType is { IsGenericType: true } dt ? dt.GetGenericArguments() : null;
            var methodArgs = method is MethodInfo { IsGenericMethod: true } mi ? mi.GetGenericArguments() : null;
            for (int i = 0; i < il.Length;)
            {
                short value = il[i] == 0xfe ? (short)(0xfe00 | il[i + 1]) : il[i];
                i += il[i] == 0xfe ? 2 : 1;
                if (!codes.TryGetValue(value, out var op)) yield break; // not IL we can follow
                if (op.OperandType == OperandType.InlineMethod)
                {
                    MethodBase? target = null;
                    try { target = method.Module.ResolveMethod(BitConverter.ToInt32(il, i), typeArgs, methodArgs); }
                    catch (Exception) { }
                    if (target != null) yield return target;
                }
                i += op.OperandType switch
                {
                    OperandType.InlineNone => 0,
                    OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                    OperandType.InlineVar => 2,
                    OperandType.InlineI8 or OperandType.InlineR => 8,
                    OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i),
                    _ => 4,
                };
            }
        }

        /// <summary>Every instruction of a method, in order, with the field it names (null for non-field operands).</summary>
        internal static List<(OpCode Op, FieldInfo? Field)> FieldOps(MethodBase method)
        {
            var ops = new List<(OpCode, FieldInfo?)>();
            var codes = Codes();
            var il = method.GetMethodBody()?.GetILAsByteArray();
            if (il == null) return ops;
            for (int i = 0; i < il.Length;)
            {
                short value = il[i] == 0xfe ? (short)(0xfe00 | il[i + 1]) : il[i];
                i += il[i] == 0xfe ? 2 : 1;
                var op = codes[value];
                ops.Add((op, op.OperandType == OperandType.InlineField ? method.Module.ResolveField(BitConverter.ToInt32(il, i)) : null));
                i += op.OperandType switch
                {
                    OperandType.InlineNone => 0,
                    OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                    OperandType.InlineVar => 2,
                    OperandType.InlineI8 or OperandType.InlineR => 8,
                    OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i),
                    _ => 4,
                };
            }
            return ops;
        }
    }

    public sealed class StaticTablesGuardTests
    {
        /// <summary>
        /// Lane B363: no FFXU code (runtime or test) re-runs a static constructor. <c>Type.TypeInitializer.Invoke</c> and
        /// <c>RuntimeHelpers.RunClassConstructor</c> on an already initialised type give its <c>static readonly</c> fields
        /// new objects while compiled code keeps the old, freed ones: release 185's EditMode crashes.
        /// </summary>
        [Test]
        public void NoFfxuCodeRerunsAStaticConstructor()
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => a.GetName().Name!.StartsWith("FFXU", StringComparison.Ordinal) && !a.IsDynamic)
                .ToList();
            Assert.That(assemblies.Select(a => a.GetName().Name), Does.Contain("FFXU.Runtime").And.Contain("FFXU.Tests.EditMode"),
                "the census sees the runtime and the tests");
            var hits = new List<string>();
            int methods = 0;
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static
                | BindingFlags.DeclaredOnly;
            foreach (var assembly in assemblies)
            {
                Type[] types;
                try { types = assembly.GetTypes(); }
                catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray()!; }
                foreach (var type in types)
                    foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
                    {
                        methods++;
                        if (type == typeof(StaticTablesGuardTests) && method.Name.StartsWith("Planted", StringComparison.Ordinal)) continue;
                        var hit = RerunHit(method);
                        if (hit != null) hits.Add($"{type.FullName}.{method.Name} -> {hit}");
                    }
            }
            TestContext.WriteLine($"B363 census: {assemblies.Count} assemblies, {methods} methods, {hits.Count} static-constructor re-runs");
            Assert.That(methods, Is.GreaterThan(1000), "the census read the assemblies' IL");
            Assert.That(hits, Is.Empty, "re-running a static constructor leaves compiled code on freed objects (lane B363)");
        }

        private static bool RerunsAStaticConstructor(MethodBase target) =>
            (target.DeclaringType == typeof(Type) && target.Name == "get_TypeInitializer")
            || (target.DeclaringType == typeof(RuntimeHelpers) && target.Name == nameof(RuntimeHelpers.RunClassConstructor));

        /// <summary>
        /// What in <paramref name="method"/> can re-run a static constructor, or null. Besides the two direct ways, a
        /// method that both looks up a constructor by reflection and calls <c>MethodBase.Invoke</c> counts (review of
        /// B363: <c>GetConstructors(Static | NonPublic).Single().Invoke(null, null)</c> runs the type initialiser too, and
        /// the C# compiler emits it as <c>MethodBase::Invoke</c>, so the receiver's kind can't be told from the call).
        /// </summary>
        private static string? RerunHit(MethodBase method)
        {
            bool findsConstructor = false, invokes = false;
            foreach (var target in IlCalls.CallsIn(method))
            {
                if (RerunsAStaticConstructor(target)) return $"{target.DeclaringType?.Name}.{target.Name}";
                if (target.DeclaringType == typeof(Type) && target.Name is "GetConstructors" or "GetConstructor") findsConstructor = true;
                if (typeof(MethodBase).IsAssignableFrom(target.DeclaringType) && target.Name == "Invoke") invokes = true;
            }
            return findsConstructor && invokes ? "a constructor found by reflection and invoked" : null;
        }

        /// <summary>The census's own check: it finds the planted calls (these methods' IL holds them; they never run).</summary>
        [Test]
        public void TheCensusFindsAPlantedCall()
        {
            foreach (var name in new[] { nameof(PlantedNeverRun), nameof(PlantedConstructorInvokeNeverRun) })
            {
                var planted = typeof(StaticTablesGuardTests).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!;
                Assert.That(RerunHit(planted), Is.Not.Null, name);
            }
        }

        // never called: the census test's planted positives
        private static ConstructorInfo? PlantedNeverRun() => typeof(GameInput).TypeInitializer;
        private static object? PlantedConstructorInvokeNeverRun() =>
            typeof(GameInput).GetConstructors(BindingFlags.Static | BindingFlags.NonPublic).Single().Invoke(null, null);

        [Test]
        public void TheGuardWatchesTheActionTablesAndTheCounters()
        {
            Assert.That(StaticTablesGuard.WatchedNames,
                Is.SupersetOf(new[] { "KeyActions", "PadActions", "PadBits", "PadNames", "PressesSent", "WithholdPending", "QuietTapsFed" }));
        }

        [Test]
        public void TheCountersAreWatchedForIdentityOnly()
        {
            // Lane B476 review: a run-time count is not a fixed table. A test that feeds presses or quiet taps (through
            // GameInput.Poll) changes it, and that must not fail the guard as a corrupted table.
            foreach (var name in new[] { "PressesSent", "WithholdPending", "QuietTapsFed" })
                Assert.That(StaticTablesGuard.WatchedContents(name), Is.Null, $"{name} is a counter");
            Assert.That(StaticTablesGuard.WatchedContents("KeyActions"), Is.Not.Null, "an action table is watched for its values");
        }

        [Test]
        public void TheGuardSeesAChangedEntry()
        {
            StaticTablesGuard.Rearm();
            Assert.That(StaticTablesGuard.Check(), Is.Null, "unchanged tables pass");
            var keys = GameInput.KeyActions;
            var first = keys[0];
            try
            {
                keys[0] = (-1, first.Name);
                Assert.That(StaticTablesGuard.Check(), Does.Contain("KeyActions[0] is (-1, Up)"), "a changed entry is caught");
            }
            finally { keys[0] = first; StaticTablesGuard.Rearm(); }
            Assert.That(StaticTablesGuard.Check(), Is.Null, "restored, the guard is quiet again");
        }

        /// <summary>
        /// Lane B42's check without re-running the static constructor (B363): GameInput's static initialiser stores
        /// <c>TurnIdentity</c> before <c>Turn</c>, so <c>Turn</c> starts as the identity, not the zero vector.
        /// </summary>
        [Test]
        public void TheStaticInitialiserStoresTurnIdentityBeforeTurn()
        {
            Assert.That(TurnStartProblem(typeof(GameInput), nameof(GameInput.TurnIdentity), nameof(GameInput.Turn)), Is.Null);
        }

        /// <summary>
        /// The IL check's own test (review of B363): a static constructor that sets Turn from the identity and then
        /// overwrites it (here <c>= default</c>, an <c>ldsflda; initobj</c> the store-order check never saw) is caught.
        /// </summary>
        [Test]
        public void TheTurnCheckCatchesALaterOverwrite()
        {
            Assert.That(TurnStartProblem(typeof(PlantedTurnOverwritten), nameof(PlantedTurnOverwritten.Identity),
                nameof(PlantedTurnOverwritten.Turn)), Is.Not.Null);
            Assert.That(TurnStartProblem(typeof(PlantedTurnFromIdentity), nameof(PlantedTurnFromIdentity.Identity),
                nameof(PlantedTurnFromIdentity.Turn)), Is.Null);
        }

        /// <summary>
        /// Null when <paramref name="type"/>'s static constructor stores <paramref name="identity"/> and then sets
        /// <paramref name="turn"/> once, straight from it (<c>ldsfld identity; stsfld turn</c>), and never touches
        /// <paramref name="turn"/> otherwise; else what is wrong.
        /// </summary>
        private static string? TurnStartProblem(Type type, string identity, string turn)
        {
            var cctor = type.GetConstructors(BindingFlags.Static | BindingFlags.NonPublic).Single();
            var code = IlCalls.FieldOps(cctor);
            int identitySet = code.FindIndex(x => x.Op == OpCodes.Stsfld && x.Field?.Name == identity);
            if (identitySet < 0) return $"{identity} is not set by the static initialiser";
            var touches = Enumerable.Range(0, code.Count).Where(i => code[i].Field?.Name == turn).ToList();
            if (touches.Count != 1) return $"{turn} is used {touches.Count} times in the static initialiser, not set once";
            int at = touches[0];
            if (code[at].Op != OpCodes.Stsfld) return $"{turn} is touched by {code[at].Op}, not stored";
            if (at < identitySet) return $"{turn} is set before {identity}";
            if (at == 0 || code[at - 1].Op != OpCodes.Ldsfld || code[at - 1].Field?.Name != identity)
                return $"{turn} is not set straight from {identity}";
            return null;
        }

        // the turn check's planted cases (never used at run time)
        private static class PlantedTurnOverwritten
        {
            internal static readonly UnityEngine.Vector4 Identity = new UnityEngine.Vector4(1, 0, 0, 1);
            internal static UnityEngine.Vector4 Turn = Identity;
            static PlantedTurnOverwritten() { Turn = default; }
        }

        private static class PlantedTurnFromIdentity
        {
            internal static readonly UnityEngine.Vector4 Identity = new UnityEngine.Vector4(1, 0, 0, 1);
            internal static UnityEngine.Vector4 Turn = Identity;
        }
    }
}
