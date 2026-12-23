// FFXU (lane B600, mp-figures): a Remastered room is held black until its plants are ready. FoliageRuntime decides that at
// 160, after the figures placed their tags (130), and the tags lie over the picture: without this the first held frame
// would show them on black.
#nullable enable
using UnityEngine;

namespace FFXU.Runtime.Field
{
    [DefaultExecutionOrder(165)] // after FoliageRuntime (160), before the panels are updated
    internal sealed class RemoteFigureTagCover : MonoBehaviour
    {
        private void LateUpdate()
        {
            if (RemoteFigureStage.Instance is { } stage) stage.CoverTags(Effects.ScreenFilterView.HoldBlack);
        }
    }
}
