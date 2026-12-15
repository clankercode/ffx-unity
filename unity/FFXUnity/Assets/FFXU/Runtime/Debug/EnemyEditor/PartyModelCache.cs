// FFXU (lane B414 part 1): resident staged cache of the seven party members' models, the aeons' cache's
// machinery (<see cref="ResidentModelCache"/>) pointed at c001-c007.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// Preloads the playable party members' chr models (Tidus c001, Yuna c002, Auron c003, Kimahri c004,
    /// Wakka c005, Lulu c006, Rikku c007) once in the background after startup, the way
    /// <see cref="AeonModelCache"/> keeps the aeons, and keeps the imports resident for the session: the party
    /// picker's and the menu model views' <c>library.Load("chr", ...)</c> calls then complete on the spot, so
    /// their first open no longer waits on a load. Its staged, framed instances are also the loading showcase's
    /// party pool (borrow/return, like the aeons); entries nobody borrows sit disabled with zero per-frame work.
    /// <c>--no-party-preload</c> turns the preload off, and it stays off below <see cref="MinSystemMemoryMb"/> of system
    /// memory. It starts only once the aeons' preload is done or off (<see cref="StateView3D"/>), so the two never share
    /// the library's load slots and each preload line's memory figure is its own.
    /// </summary>
    internal static class PartyModelCache
    {
        /// <summary>The playable party members (the brief: c001-c007; c008 is Tidus's blitzball look, not a party member).
        /// Declared before <see cref="Cache"/>: static initializers run in declaration order.</summary>
        internal static readonly string[] PartyModels =
        {
            "c001", "c002", "c003", "c004", "c005", "c006", "c007",
        };

        /// <summary>
        /// Below this much system memory the party preload stays off (review of lane B414: ~66 MB of imports and staged
        /// instances the party picker and menu views otherwise load on first open; a small machine keeps its memory).
        /// </summary>
        internal const int MinSystemMemoryMb = 8192;

        private static readonly ResidentModelCache Cache =
            new(PartyModels, "party-preload", "party-preload", "FFXU party model cache stage", MinSystemMemoryMb);

        /// <summary><c>--no-party-preload</c>, or a machine below <see cref="MinSystemMemoryMb"/>.</summary>
        internal static bool Disabled => Cache.Disabled;

        internal static bool PreloadStarted => Cache.PreloadStarted;
        internal static bool PreloadDone => Cache.PreloadDone;
        internal static int ReadyCount => Cache.ReadyCount;
        internal static int FailedCount => Cache.FailedCount;
        internal static double PreloadSeconds => Cache.PreloadSeconds;
        internal static double MaxTickMs => Cache.MaxTickMs;
        internal static double TotalMainMs => Cache.TotalMainMs;
        internal static int YieldedTicks => Cache.YieldedTicks;
        internal static long PreloadAllocatedBytes => Cache.PreloadAllocatedBytes;
        internal static long PreloadGfxBytes => Cache.PreloadGfxBytes;
        internal static long PreloadManagedBytes => Cache.PreloadManagedBytes;

        internal static bool HasReady(string modelName) => Cache.HasReady(modelName);

        internal static bool HasFailed(string modelName) => Cache.HasFailed(modelName);

        /// <summary>Moves <paramref name="modelName"/> to the front of the preload queue if it has not finished yet.</summary>
        internal static void Prioritize(string modelName) => Cache.Prioritize(modelName);

        /// <summary>Whether <paramref name="modelName"/> is staged, alive and not borrowed: the loading showcase's
        /// party pool skips busy entries.</summary>
        internal static bool IsFree(string modelName) => Cache.IsFree(modelName);

        /// <summary>
        /// The staged, unborrowed party models (never <paramref name="except"/>), into <paramref name="into"/>
        /// (cleared first). Zero allocation: the loading showcase's picker asks on every frame of play.
        /// </summary>
        internal static void CollectFree(List<string> into, string? except = null) => Cache.CollectFree(into, except);

        /// <summary>
        /// Borrows a resident staged party entry for <paramref name="borrower"/>. Returns false if the model is not
        /// staged yet or is currently borrowed by another borrower.
        /// </summary>
        internal static bool TryBorrow(string modelName, IAeonBorrower borrower, out AeonModelCache.StagedEntry? entry) =>
            Cache.TryBorrow(modelName, borrower, out entry);

        /// <summary>Returns a borrowed entry and deactivates its GameObject so it costs zero work while unused.</summary>
        internal static void Return(AeonModelCache.StagedEntry? entry, IAeonBorrower borrower) => Cache.Return(entry, borrower);

        /// <summary>
        /// Advances background startup preloading by one non-blocking step (called from <see cref="StateView3D"/>,
        /// after the aeons' tick: the same yield rules — map loads, character loads, the load hold).
        /// </summary>
        internal static void TickPreload(ClassicLibrary? library, Snapshot? s, string shownMapLevel, bool loadHoldActive = false) =>
            Cache.TickPreload(library, s, shownMapLevel, loadHoldActive);

        /// <summary>EditMode test seam: registers a pre-instantiated synthetic model directly in the resident cache.</summary>
        internal static bool RegisterForTest(string modelName, ClassicLibrary.Instance instance, ReserveIdle.Clip? clip = null) =>
            Cache.RegisterForTest(modelName, instance, clip);

        /// <summary>EditMode test seam: runs the preload's post-instantiate build pipeline one tick at a time.</summary>
        internal static void BeginBuildForTest(string modelName, ClassicLibrary.Instance instance, ReserveIdle.Clip? clip) =>
            Cache.BeginBuildForTest(modelName, instance, clip);

        internal static bool StepBuildForTest() => Cache.StepBuildForTest();

        /// <summary>Releases all cached instances and stage objects (called on world teardown and test reset).</summary>
        internal static void Dispose() => Cache.Dispose();

        internal static void ResetForTests() => Dispose();
    }
}
