#nullable enable
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime
{
    public sealed class StateOverlay : MonoBehaviour
    {
        [SerializeField] private GameObject? _layer;
        [SerializeField] private PanelSettings? _panel;
        private Label? _label;
        private bool _visible;
        private double _next;

        private void OnEnable()
        {
            if (_layer != null)
            {
                _layer.SetActive(false);
                _visible = false;
                return;
            }
            _panel = ScriptableObject.CreateInstance<PanelSettings>();
            _panel.sortingOrder = 40;
            _panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>("StateOverlayTheme");
            _layer = new GameObject("State overlay panel");
            _layer.transform.SetParent(transform, false);
            _layer.SetActive(false);
            var document = _layer.AddComponent<UIDocument>();
            document.panelSettings = _panel;
        }

        private void Update()
        {
            if (Keyboard.current?.f10Key.wasPressedThisFrame == true) Toggle();
            if (!_visible || _label == null || Time.realtimeSinceStartupAsDouble < _next) return;
            if (GameHost.Instance is not { Started: true, Game: { } game } host) return;
            _next = Time.realtimeSinceStartupAsDouble + 0.2;
            var snapshot = host.View.Current;
            var state = game.State;
            if (snapshot == null) { _label.text = "FFX · waiting for game state"; return; }
            string camera = host.View.Camera()?.Transform.Origin.ToString("F1") ?? "—";
            _label.text = $"FFX  /  STATE\nUpdate   {snapshot.Update}   •   {snapshot.GameTime:F2} s\n"
                + $"Map   {snapshot.World.Map}  {snapshot.World.Level}\nEntrance   {snapshot.World.Entrance}   •   Story   {snapshot.World.Story}\n"
                + $"Camera   {camera}\nActors   {snapshot.Actors.Count}   •   Audio   {state.AudioQueuedMs:F0} ms\n"
                + $"Core   {game.Version.library_version}   •   F10 to hide";
        }

        private void Toggle()
        {
            if (_layer == null) return;
            _visible = !_visible;
            _layer.SetActive(_visible);
            if (!_visible) return;
            var root = _layer.GetComponent<UIDocument>().rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            _label = new Label { pickingMode = PickingMode.Ignore };
            var s = _label.style;
            s.position = Position.Absolute;
            s.top = 12; s.right = 12;
            s.paddingLeft = 14; s.paddingRight = 14; s.paddingTop = 8; s.paddingBottom = 8;
            s.color = new Color(0.85f, 0.94f, 1);
            s.backgroundColor = new Color(0.04f, 0.08f, 0.13f, 0.92f);
            s.borderLeftWidth = 2;
            s.borderLeftColor = new Color(0.35f, 0.78f, 0.86f);
            root.Add(_label);
            _next = 0;
        }

        private void OnDestroy() { if (_panel != null) Destroy(_panel); }
    }
}
