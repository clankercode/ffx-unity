// FFXU (lane R1, fx-remaster): FFXU's own recreated effects.
using UnityEngine;

namespace FFXU.Runtime.Effects.Remaster
{
    /// <summary>Registers the effects FFXU ships. A mod replaces one by registering its own under the same key.</summary>
    public static partial class RemasterDefaults
    {
        public static void Install(Transform parent)
        {
            EffectReplacements.Register(EffectReplacements.FootstepKey(FootSurfaces.Sand), new SandFootsteps(parent), RemasterRuntime.FootstepsSetting);
            InstallPyreflies(parent);
        }
        static partial void InstallPyreflies(Transform parent);
    }
}
