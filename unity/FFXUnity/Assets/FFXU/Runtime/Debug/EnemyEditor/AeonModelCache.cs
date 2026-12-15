// FFXU (lane B392, aeons-page-ux; lane B414 part 1 moved the machinery into ResidentModelCache): background
// startup preload and resident staged cache of all ten aeon menu models.
#nullable enable
using System.Collections.Generic;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// Anyone that can hold a staged resident model entry while it shows: the enemy/aeon previews
    /// (<see cref="EnemyModelPreview"/>), lane B414's loading showcase (<c>FFXU.Runtime.Setup.LoadingView</c>) and
    /// the party cache (<see cref="PartyModelCache"/>). A tag, not a contract:
    /// <see cref="AeonModelCache.TryBorrow"/>, <see cref="PartyModelCache.TryBorrow"/> and their
    /// <c>Return</c> use it to tell one borrower from another.
    /// </summary>
    internal interface IAeonBorrower { }

    /// <summary>
    /// Preloads all ten playable aeons' menu models (meshes, textures, battle idle clips, rigid-part base tables, and
    /// framed offscreen instances) once in the background after startup and keeps them resident for the session.
    /// <para>
    /// Both <see cref="UI.FieldMenu.AeonsPage"/> and <see cref="UI.Battle.AeonPreviewPane"/> borrow directly from this
    /// cache through <see cref="EnemyModelPreview"/>, so switching aeons shows the posed 3D model on the very first
    /// frame (zero placeholder-letter frames, zero re-instantiation, zero re-framing). Inactive entries sit disabled
    /// on <see cref="EnemyModelPreview.ShowcaseLayer"/> with zero per-frame work while menus are closed.
    /// </para>
    /// <para>
    /// Lane B414 part 1: the machinery (queue, parallel reads, incremental framing, borrow/return, metrics) lives in
    /// <see cref="ResidentModelCache"/>, shared with <see cref="PartyModelCache"/>; this class is the aeons' API.
    /// </para>
    /// </summary>
    internal static class AeonModelCache
    {
        /// <summary>
        /// All ten playable aeons' chr models (<c>g_PlayerModels[8..17]</c>): Valefor (s001), Ifrit (s002),
        /// Ixion (s003), Shiva (s004), Bahamut (s006), Anima (s007), Yojimbo (s008), Cindy (s009), Sandy (s010),
        /// Mindy (s011). Declared before <see cref="Cache"/>: static initializers run in declaration order.
        /// </summary>
        internal static readonly string[] AllModels =
        {
            "s001", "s002", "s003", "s004", "s006", "s007", "s008", "s009", "s010", "s011",
        };

        private static readonly ResidentModelCache Cache =
            new(AllModels, "aeon-preload", "aeon-preload", "FFXU aeon model cache stage");

        internal sealed class StagedEntry
        {
            public readonly string ModelName;
            public readonly GameObject Pivot;
            public readonly ClassicLibrary.Instance Instance;
            public readonly StateView3D.BoneDriver Bones;
            public readonly ReserveIdle.Clip? Clip;
            public readonly List<EnemyModelPreview.DrawCall> Draws = new();
            public readonly SkinMirrorCull MirrorCull = new();
            public int MirrorRevision = -1;
            public EnemyModelPreview.CameraFrame SquareFrame;
            public EnemyModelPreview.CameraFrame RoundFrame;
            public IAeonBorrower? Borrower;

            public StagedEntry(
                string modelName,
                GameObject pivot,
                ClassicLibrary.Instance instance,
                StateView3D.BoneDriver bones,
                ReserveIdle.Clip? clip)
            {
                ModelName = modelName;
                Pivot = pivot;
                Instance = instance;
                Bones = bones;
                Clip = clip;
            }
        }

        /// <summary><c>--no-aeon-preload</c> was given.</summary>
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

        internal static bool IsAeonModel(string modelName)
        {
            for (int i = 0; i < AllModels.Length; i++)
                if (string.Equals(AllModels[i], modelName, System.StringComparison.Ordinal)) return true;
            return false;
        }

        internal static bool HasReady(string modelName) => Cache.HasReady(modelName);

        internal static bool HasFailed(string modelName) => Cache.HasFailed(modelName);

        /// <summary>Moves <paramref name="modelName"/> to the front of the preload queue if it has not finished yet.</summary>
        internal static void Prioritize(string modelName) => Cache.Prioritize(modelName);

        /// <summary>Whether <paramref name="modelName"/> is staged, alive and not borrowed: the loading showcase's
        /// pool skips busy aeons (never steals one from the Aeons page or an enemy preview).</summary>
        internal static bool IsFree(string modelName) => Cache.IsFree(modelName);

        /// <summary>
        /// The staged, unborrowed aeon models (never <paramref name="except"/>), into <paramref name="into"/>
        /// (cleared first). Zero allocation: the loading showcase's picker asks on every frame of play.
        /// </summary>
        internal static void CollectFree(List<string> into, string? except = null) => Cache.CollectFree(into, except);

        /// <summary>
        /// Borrows a resident staged aeon entry for <paramref name="borrower"/>. Returns false if the model is not
        /// staged yet or is currently borrowed by another preview.
        /// </summary>
        internal static bool TryBorrow(string modelName, IAeonBorrower borrower, out StagedEntry? entry) =>
            Cache.TryBorrow(modelName, borrower, out entry);

        /// <summary>Returns a borrowed entry and deactivates its GameObject so it costs zero work while unused.</summary>
        internal static void Return(StagedEntry? entry, IAeonBorrower borrower) => Cache.Return(entry, borrower);

        /// <summary>True while a map transition, room character load, or load hold is active so preload yields.</summary>
        internal static bool ShouldYield(Snapshot? s, string shownMapLevel, bool loadHoldActive = false)
        {
            if (loadHoldActive) return true;
            if (s != null)
            {
                var w = s.World;
                if (w.MapLoading || w.MapChange || w.SceneLoading || w.CharactersLoading != 0) return true;
                if (MapPrefetch.IsMapLevel(w.Level) && shownMapLevel != w.Level) return true;
            }
            return false;
        }

        /// <summary>
        /// Advances background startup preloading by one non-blocking step (called from <see cref="StateView3D"/>).
        /// Yields whenever a map load, character load, or room load hold is active so startup preload never delays room reveal.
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
