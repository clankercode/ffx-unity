// FFXU (lane B59, intro-fire): runtime coordinator for Pass::Ui2d opening fade/credits overlay,
// Remastered fire look (opening campfire + detected braziers), and opening pyreflies.
#nullable enable
using System.Collections.Generic;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using UnityEngine;

namespace FFXU.Runtime.Looks.Fire
{
    [DefaultExecutionOrder(155)]
    internal sealed class FireRuntime : MonoBehaviour
    {
        internal static FireRuntime? Instance { get; private set; }
        internal Ui2dOverlay? Ui2d { get; private set; }
        internal FireReplacement? Fire { get; private set; }
        internal OpeningPyreflies? Pyreflies { get; private set; }

        private readonly List<FireSource> _detected = new List<FireSource>(FireDetector.MaxDetected);
        private bool _ui2dAdded;
        private bool _fireRegistered;
        private bool _pyrefliesRegistered;
        private bool _lastFireOn;
        private bool _fireSettingApplied;
        private int _lastDetectRevision = -1;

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
            Fire = new FireReplacement();
            Pyreflies = new OpeningPyreflies();
            RegisterReplacements();
            IntroFireSelfTest.Install(this);
        }

        private void RegisterReplacements()
        {
            if (Fire != null && !_fireRegistered)
            {
                EffectReplacements.Register(FireReplacement.CampfireKey, Fire, FireLook.Setting);
                _fireRegistered = true;
                SyncFireSetting(force: true);
            }
            if (Pyreflies != null && !_pyrefliesRegistered)
            {
                OpeningPyreflies.Register(Pyreflies);
                _pyrefliesRegistered = true;
            }
        }

        private void SyncFireSetting(bool force)
        {
            bool on = FireLook.On;
            if (!force && _fireSettingApplied && on == _lastFireOn) return;
            _fireSettingApplied = true;
            _lastFireOn = on;
            EffectReplacements.SetEnabled(FireLook.Setting, on);
        }

        private void LateUpdate()
        {
            SyncFireSetting(force: false);

            var effects = EffectsRuntime.Instance;
            var world = StateView3D.Instance;
            if (effects == null || effects.Draw == null || world == null)
            {
                ShowUi2d(false);
                return;
            }

            if (Ui2d != null)
            {
                Ui2d.Sync(effects.Draw.Capture, effects.Draw.Revision, world.TextureRequests);
                ShowUi2d(Ui2d.HasDraws);
            }

            if (Fire != null)
            {
                if (!FireLook.On)
                {
                    if (_detected.Count > 0)
                    {
                        _detected.Clear();
                        Fire.SetExtraFires(_detected);
                    }
                }
                else if (_lastDetectRevision != effects.Draw.Revision)
                {
                    _lastDetectRevision = effects.Draw.Revision;
                    FireDetector.DetectExtraFires(effects.Draw.Capture, effects.Draw.IdOf, _detected);
                    Fire.SetExtraFires(_detected);
                }
            }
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
            if (_pyrefliesRegistered)
            {
                _pyrefliesRegistered = false;
                OpeningPyreflies.Unregister();
            }
            Pyreflies?.Dispose();
            Pyreflies = null;
            if (_fireRegistered)
            {
                _fireRegistered = false;
                EffectReplacements.Unregister(FireReplacement.CampfireKey);
            }
            Fire?.Dispose();
            Fire = null;
            Ui2d?.Dispose();
            Ui2d = null;
            if (Instance == this) Instance = null;
        }
    }
}
