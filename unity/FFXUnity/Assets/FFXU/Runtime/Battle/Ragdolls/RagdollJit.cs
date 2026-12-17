// FFXU (lane B488, underwater-ragdoll-cost): the ragdolls' methods compiled before the self-test's cost phase measures.
#nullable enable
using System.Reflection;

namespace FFXU.Runtime.Battle.Ragdolls
{
    /// <summary>
    /// Lane B488: compiles the ragdolls' methods before the self-test's cost phase measures. Mono compiles a method on
    /// its first call; in the player the first steps after a body fell asleep put 64 bytes into a measured frame.
    /// Compiling them first took that away (two runs each way; which object the bytes are was not found). Called once,
    /// by the self-test (<c>RagdollSelfTest.StartCostRecorders</c>): nothing in the game calls it. Under IL2CPP there is
    /// nothing to compile. Like <c>PcMenuJit</c>, it compiles a method and not what that calls.
    /// </summary>
    internal static class RagdollJit
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        /// <summary>
        /// Compiles every method and constructor the ragdolls' types declare (nested types too) and says how many; one
        /// that cannot be compiled is left out.
        /// </summary>
        internal static int Prepare()
        {
#if ENABLE_IL2CPP
            return 0;
#else
            int count = 0;
            foreach (var type in typeof(RagdollDirector).Assembly.GetTypes())
            {
                if (type.Namespace != typeof(RagdollDirector).Namespace) continue;
                foreach (var method in type.GetMethods(Any))
                {
                    if (method.IsAbstract || method.ContainsGenericParameters) continue;
                    try { method.MethodHandle.GetFunctionPointer(); count++; }
                    catch (System.Exception) { }
                }
                foreach (var ctor in type.GetConstructors(Any))
                {
                    try { ctor.MethodHandle.GetFunctionPointer(); count++; }
                    catch (System.Exception) { }
                }
            }
            return count;
#endif
        }
    }
}
