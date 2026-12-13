// FFXU (lane B258): one shared detail-mesh sync helper for every stage that shows a ClassicLibrary.Instance.
#nullable enable
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.Hair;
using FFXU.Runtime.Looks.ModelDetail;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B258: keeps any staged <see cref="ClassicLibrary.Instance"/> (<c>PartyPickerStage</c>,
    /// <c>LoadingView</c>, <c>SpoilsModelStage</c>, <c>EnemyModelPreview</c>, <c>StateView3D</c>) in sync with
    /// asynchronous hair, smooth-hands and garment preparation, and with live look/setting changes.
    /// <para>
    /// Cheap when the instance is already current (no allocation, no mesh scan). When a background job finishes
    /// after a stage opened (for example after a load wait timed out, or after a look switch), calling
    /// <see cref="Sync(ClassicLibrary.Instance?, out bool)"/> swaps the prepared meshes and hair materials in and
    /// sets <c>swapped = true</c> so the caller can rebuild its cached draw list and mark cached targets dirty.
    /// </para>
    /// </summary>
    internal static class StageDetailSync
    {
        /// <summary>True when <paramref name="instance"/> has pending async detail work or stale look/settings state.</summary>
        internal static bool NeedsSync(ClassicLibrary.Instance? instance) =>
            NeedsSync(instance, ModelDetailSettings.SmoothHandsEnabled);

        /// <summary><see cref="NeedsSync(ClassicLibrary.Instance?)"/> for an explicit <paramref name="wantSmooth"/>.</summary>
        internal static bool NeedsSync(ClassicLibrary.Instance? instance, bool wantSmooth)
        {
            if (instance == null || instance.Root == null || instance.OwnerAsset == null || LiveLook.ClassicOnly)
                return false;
            if (instance.DetailPending) return true;
            if (instance.DetailLookRev != LiveLook.Revision
                || instance.DetailSettingsRev != ModelDetailSettings.Revision
                || instance.DetailHairEnabled != PartyHairSettings.Enabled
                || instance.DetailClassic != LiveLook.Classic)
                return true;
            return instance.AppliedSmooth != wantSmooth
                || instance.AppliedHairSurfaceSetting != instance.OwnerAsset.WantsHairSurface;
        }

        /// <summary>
        /// Syncs <paramref name="instance"/> with the current look and detail settings. Sets <paramref name="swapped"/>
        /// when any mesh, hair variant or hair sheet changed on the instance. Returns true when all detail meshes are
        /// ready (no background job pending).
        /// </summary>
        internal static bool Sync(ClassicLibrary.Instance? instance, out bool swapped) =>
            Sync(instance, ModelDetailSettings.SmoothHandsEnabled, out swapped);

        /// <summary><see cref="Sync(ClassicLibrary.Instance?, out bool)"/> for an explicit <paramref name="wantSmooth"/>.</summary>
        internal static bool Sync(ClassicLibrary.Instance? instance, bool wantSmooth, out bool swapped)
        {
            swapped = false;
            if (!NeedsSync(instance, wantSmooth)) return true;
            var inst = instance!;
            int swapsBefore = ClassicLibrary.MeshSwaps;
            var hairBefore = inst.HairApplied;
            var drawsBefore = inst.HairDraws;
            bool ready = inst.SyncDetailMeshes(wantSmooth);
            swapped = ClassicLibrary.MeshSwaps != swapsBefore
                || inst.HairApplied != hairBefore
                || !ReferenceEquals(inst.HairDraws, drawsBefore);
            return ready;
        }
    }
}
