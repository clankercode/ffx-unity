// FFXU (lane B59, intro-fire): runtime coordinator for Pass::Ui2d opening fade/credits overlay,
// Remastered fire look, and opening pyreflies.
#nullable enable
using FFXU.Runtime.Effects;
using UnityEngine;

namespace FFXU.Runtime.Looks.Fire
{
    [DefaultExecutionOrder(155)]
    internal sealed class FireRuntime : MonoBehaviour
    {
        internal static FireRuntime? Instance { get; private set; }
        internal Ui2dOverlay? Ui2d { get; private set; }
        private bool _ui2dAdded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameHost.Instance != null && Instance == null)
                GameHost.Instance.gameObject.AddComponent<FireRuntime>();
        }

        private void Awake()
        {
            Instance = this;
            Ui2d = new Ui2dOverlay();
        }

        private void LateUpdate()
        {
            var effects = EffectsRuntime.Instance;
            var world = StateView3D.Instance;
            if (Ui2d == null) return;
            if (effects == null || effects.Draw == null || world == null)
            {
                ShowUi2d(false);
                return;
            }
            Ui2d.Sync(effects.Draw.Capture, effects.Draw.Revision, world.TextureRequests);
            ShowUi2d(Ui2d.HasDraws);
        }

        private void ShowUi2d(bool on)
        {
            if (Ui2d == null || on == _ui2dAdded) return;
            if (on) LookPasses.Add(Ui2d.RenderPass);
            else LookPasses.Remove(Ui2d.RenderPass);
            _ui2dAdded = on;
        }

        private void OnDestroy()
        {
            ShowUi2d(false);
            Ui2d?.Dispose();
            Ui2d = null;
            if (Instance == this) Instance = null;
        }
    }
}
