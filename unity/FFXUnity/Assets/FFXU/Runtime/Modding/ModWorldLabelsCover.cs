// FFXU (lane mp-stage1-polish): the labels mods stand in the field are UI and lie over the picture, so a fade of the game
// or the black a room is held under after a load does not cover them. They are seen as far as the picture is, by the
// same rule as the other players' name tags (RemoteFigureTagCover).
#nullable enable
using FFXU.Runtime.Field;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Modding
{
    [DefaultExecutionOrder(165)] // after ModRuntime (150) placed the labels, EffectsRuntime (150) and FoliageRuntime (160)
    internal sealed class ModWorldLabelsCover : MonoBehaviour
    {
        private PcMenuBackdrop? _menu;

        private void LateUpdate()
        {
            if (ModRuntime.Instance?.WorldLabelsView is { } labels) labels.Cover(RemoteFigureTagCover.Now(ref _menu));
        }
    }
}
