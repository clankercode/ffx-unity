// FFXU (lane B146, follow-smooth): the battle UI's followers placed after the camera.
using UnityEngine;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Lane B146: <see cref="Ui"/> and <see cref="StateView3D"/> share execution order 100, so in Ui's LateUpdate the
    /// camera could still stand where the last frame put it. What the battle UI puts over a battler (the damage
    /// numbers, the target hands) is projected here instead, after StateView3D (100) and the camera modes (120) have
    /// placed the camera and posed the models, and before the mods' follow windows (150).
    /// </summary>
    [DefaultExecutionOrder(125)]
    public sealed class UiFollowers : MonoBehaviour
    {
        private void LateUpdate() => Ui.Instance?.PlaceFollowers();
    }
}
