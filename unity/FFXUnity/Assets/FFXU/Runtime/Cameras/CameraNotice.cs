// FFXU (lane B41, third-person-view): a short line at the bottom of the screen for the camera lock (Tab).
#nullable enable
using UnityEngine;

namespace FFXU.Runtime.Cameras
{
    /// <summary>
    /// One line, low in the middle of the screen, for a couple of seconds ("Camera locked: Tab to let scenes take
    /// over"). IMGUI, enabled only while a line shows, so it costs nothing otherwise.
    /// </summary>
    internal sealed class CameraNotice : MonoBehaviour
    {
        private const float Seconds = 2.5f;
        private static CameraNotice? _instance;
        private string _text = "";
        private float _until;
        private GUIStyle? _style;

        /// <summary>The line shown now ("" when none), for the self-check.</summary>
        internal static string Shown => _instance != null && _instance.enabled ? _instance._text : "";

        internal static void Show(string text)
        {
            if (_instance == null)
            {
                var go = new GameObject("FFXU camera notice") { hideFlags = HideFlags.DontSave };
                DontDestroyOnLoad(go);
                _instance = go.AddComponent<CameraNotice>();
            }
            _instance._text = text;
            _instance._until = Time.unscaledTime + Seconds;
            _instance.enabled = true;
        }

        private void Update() { if (Time.unscaledTime >= _until) enabled = false; }

        private void OnGUI()
        {
            _style ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.Max(14, Screen.height / 45) };
            _style.fontSize = Mathf.Max(14, Screen.height / 45);
            float h = _style.fontSize * 2f, w = Screen.width * .6f;
            var r = new Rect((Screen.width - w) / 2, Screen.height * .82f, w, h);
            float alpha = Mathf.Clamp01((_until - Time.unscaledTime) / .4f);
            var was = GUI.color;
            GUI.color = new Color(0, 0, 0, .55f * alpha);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = new Color(1, 1, 1, alpha);
            GUI.Label(r, _text, _style);
            GUI.color = was;
        }
    }
}
