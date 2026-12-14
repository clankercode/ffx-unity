// FFXU (lane B361, swim-hint): reproduces the swim hint (Baaj) and logs its text and layout; a picture per device.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-swim-hint</c>: from a developer save in water (Baaj's hall, developer save 104), swims
    /// forward, diving and surfacing, until the game's swim hint (a message window that names buttons) is open,
    /// then logs its text and layout rects and takes a picture per device (keyboard, Xbox, PlayStation). It passes
    /// when the hint is a block of key badges with the device's keys, left-aligned. <c>--swim-hint-dump</c> also
    /// logs every message window and the elements in the lower right of the view.
    /// <c>--swim-hint-seconds=S</c> bounds the swim. With <c>--swim-hint-dump</c> every text in the lower half of
    /// the view is logged when it changes, and the scene (control, battle, place) every 2 s.
    /// </summary>
    internal sealed class SwimHintSelfTest : MonoBehaviour
    {
        private const int Confirm = 0x1c, Up = 0xc8, Dive = 0x2d, Surface = 0x2c; // Enter, X (cross), Z (square)
        private const string Tag = "ffx swim-hint: ";
        private const string PanelFormat =
            "panel=({0:F1},{1:F1},{2:F1}x{3:F1}) view=({4:F0}x{5:F0})";
        private const string WindowFormat =
            "state={0} mode=0x{1:x2} flags=0x{2:x4} capXY=({3},{4}) choice={5} " +
            "frame=(known={6} kind={7} state={8} open={9:F2} albhed={10} anchor={11} pos=({12},{13}) " +
            "rect=({14:F1},{15:F1},{16:F1},{17:F1})) {18}";

        private static readonly PromptDevice[] Devices =
        {
            PromptDevice.Keyboard, PromptDevice.Xbox, PromptDevice.PlayStation,
        };
        private static readonly string[] DeviceNames = { "keyboard", "xbox", "playstation" };

        private readonly SelfTestProgress _stall = new("SwimHint");
        private readonly MessageWindows _frames = new();
        private readonly Dictionary<int, string> _lastLogged = new();
        private readonly Dictionary<int, double> _openSince = new();
        private readonly Dictionary<int, bool> _held = new();
        private readonly StringBuilder _dumpText = new();
        private readonly StringBuilder _labels = new();

        private string _dir = "";
        private double _seconds, _deadline, _nextTap, _lastDump, _hintSince, _phaseUntil;
        private string _lastLabels = "";
        private int _cycle, _device, _settle, _hintWindow = -1;
        private bool _done, _dump, _capturing, _classicShot, _shotQueued, _blocksOk = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-swim-hint"))
                new GameObject("Swim hint check").AddComponent<SwimHintSelfTest>();
        }

        private void Start()
        {
            _dump = GameSettings.Flag("swim-hint-dump");
            _seconds = GameSettings.Int("swim-hint-seconds", 60);
            string arg = GameSettings.Arg("swim-hint-shots") ?? "swim-hint";
            _dir = Path.GetFullPath(Path.IsPathRooted(arg) ? arg : Path.Combine(Paths.Data, arg));
            Directory.CreateDirectory(_dir);
            Debug.Log($"{Tag}started (seconds={_seconds:F0}, dump={_dump}, dir={_dir})");
        }

        private void LateUpdate()
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (GameHost.Instance is not { Started: true, Game: { } game } host || Ui.Instance is not { } ui) return;
            if (host.StartupPackPending || host.View.Current is not { } s) return;
            if (_deadline == 0) _deadline = now + _seconds;

            string step = _hintWindow >= 0 ? $"hint w{_hintWindow}" : "swim";
            if (_stall.Check(now, step, s.Update, "the scene to keep updating"))
            {
                Finish(false, _stall.Message);
                return;
            }
            Observe(ui, s, game, now);
            if (_done) return;
            if (_hintWindow >= 0) { CaptureDevices(ui, s, now); return; }
            if (now >= _deadline)
            {
                Finish(false, $"no message window naming a button in {_seconds:F0} s of swimming " +
                    $"({_cycle} stroke(s))");
                return;
            }
            Drive(host, s, now);
        }

        /// <summary>Every message window as text: fields, frame, drawn bounds, raw codes, plain text.</summary>
        private void Observe(Ui ui, Snapshot s, FfxGame game, double now)
        {
            bool hasFrames = game.ReadMessageWindows(s.Update, _frames);
            var present = new HashSet<int>();
            foreach (var m in s.Messages)
            {
                if (m.State == 0) continue;
                present.Add(m.Window);
                var f = hasFrames && m.Window < MessageWindows.Count ? _frames.Frames[m.Window] : default;
                string raw = ui.GameText.Message(s, m);
                if (raw.Length == 0) continue;
                if (m.State == 2) { if (!_openSince.ContainsKey(m.Window)) _openSince[m.Window] = now; }
                else _openSince.Remove(m.Window);

                string bounds = Placed(ui, m.Window);
                string summary = string.Format(CultureInfo.InvariantCulture, WindowFormat,
                    m.State, m.Mode, m.Flags, m.X, m.Y, m.Choice,
                    f.Known, f.Kind, f.State, f.Openness, f.AlBhed, f.Anchor, f.PosX, f.PosY,
                    f.RectX0, f.RectY0, f.RectX1, f.RectY1, bounds);
                if (!_lastLogged.TryGetValue(m.Window, out var prev) || prev != summary)
                {
                    _lastLogged[m.Window] = summary;
                    Debug.Log($"{Tag}u={s.Update} battle={s.World.Battle} level={s.World.Level} " +
                        $"win={m.Window} {summary}\n{Tag}  raw=\"{Escaped(raw)}\" clean=\"" +
                        $"{Escaped(MessageView.Clean(raw))}\"");
                    if (_dump) Dump(ui, AreaOf(ui, m.Window), s.Update, m.Window);
                }

                // The hint: a window whose text names buttons, fully open for a moment.
                bool open = m.State == 2 && raw.Contains("{0b:") && _openSince.TryGetValue(m.Window, out double since)
                    && now - since >= 0.3 && ui.Messages.OpacityForTest(m.Window) >= 0.9f;
                if (_hintWindow >= 0 || !open) continue;
                _hintWindow = m.Window;
                _hintSince = now;
                Release();
                Debug.Log($"{Tag}u={s.Update} hint window {m.Window}: raw=\"{Escaped(raw)}\" {bounds}");
                Dump(ui, AreaOf(ui, m.Window), s.Update, m.Window);
            }
            foreach (int w in new List<int>(_openSince.Keys))
                if (!present.Contains(w)) _openSince.Remove(w);

            // Lost again (closed) before the pictures were done.
            if (_hintWindow >= 0 && !present.Contains(_hintWindow))
            {
                Debug.Log($"{Tag}u={s.Update} hint window {_hintWindow} closed at device {_device}, " +
                    $"{_settle} settle frame(s)");
                _hintWindow = -1;
                Finish(false, "the hint closed before every device's picture was taken");
            }

            if (_dump && _hintWindow < 0) LogLabels(ui, s, now);
        }

        /// <summary>The elements inside <paramref name="area"/> as text: type, name, classes, text and rect.</summary>
        private void Dump(Ui ui, Rect area, long update, int window)
        {
            if (area.width <= 0 || ui.OverlayRoot is not { } root) return;
            _dumpText.Clear();
            int lines = 0;
            Walk(root, area, 0, ref lines);
            Debug.Log($"{Tag}u={update} elements over ({R(area.x)},{R(area.y)},{R(area.width)}x{R(area.height)}) " +
                $"window={window}:\n" + (_dumpText.Length > 0 ? _dumpText.ToString() : "  (none)"));
        }

        private void Walk(VisualElement e, Rect area, int depth, ref int lines)
        {
            if (lines >= 140) return;
            Rect b = e.worldBound;
            if (e.resolvedStyle.display != DisplayStyle.None && b.width > 0 && b.height > 0 && area.Overlaps(b)
                && e.resolvedStyle.opacity > 0.05f)
            {
                lines++;
                _dumpText.Append(' ', Math.Min(depth, 14) * 2).Append(e.GetType().Name).Append(" name=\"")
                    .Append(e.name).Append("\" classes=[").Append(string.Join(" ", e.GetClasses())).Append("] rect=(")
                    .Append(R(b.x)).Append(',').Append(R(b.y)).Append(',').Append(R(b.width)).Append('x')
                    .Append(R(b.height)).Append(')');
                if (e is Label label) _dumpText.Append(" text=\"").Append(Escaped(label.text)).Append('"');
                _dumpText.Append('\n');
            }
            for (int i = 0; i < e.childCount; i++) Walk(e[i], area, depth + 1, ref lines);
        }

        /// <summary>
        /// Keyboard, Xbox, PlayStation. A device switch is drawn on a later game update, so each picture waits
        /// until the badges name that device's keys (six frames at most); then it is logged and taken.
        /// </summary>
        private void CaptureDevices(Ui ui, Snapshot s, double now)
        {
            PromptDevice device;
            if (!_capturing)
            {
                _capturing = true;
                _device = 0;
                _settle = 0;
                ButtonGlyphs.UseForTest(Devices[0]);
                Debug.Log($"{Tag}u={s.Update} hint open {now - _hintSince:F2} s: the labels per device follow");
            }
            if (_shotQueued)
            {
                _shotQueued = false;
                if (_classicShot)
                {
                    FFXU.Runtime.Looks.LiveLook.Set(false, "swim-hint");
                    Finish(_blocksOk, _blocksOk
                        ? $"{Devices.Length} device picture(s) + classic of window {_hintWindow}: its keys per device, left-aligned, white fill, corner margin"
                        : "the hint failed a layout, colour or margin check (see the key block lines)");
                    return;
                }
                if (++_device >= Devices.Length)
                {
                    _classicShot = true;
                    ButtonGlyphs.UseForTest(PromptDevice.Keyboard);
                    FFXU.Runtime.Looks.LiveLook.Set(true, "swim-hint");
                    _settle = 0;
                    return;
                }
                ButtonGlyphs.UseForTest(Devices[_device]);
                _settle = 0;
                return;
            }
            if (_classicShot)
            {
                if (!ClassicReady(ui) && ++_settle <= 6) return;
                string cblock = Describe(ui, PromptDevice.Keyboard, out bool cok);
                _blocksOk &= cok;
                Debug.Log($"{Tag}u={s.Update} device=keyboard-classic {Placed(ui, _hintWindow)} {cblock}");
                ScreenCapture.CaptureScreenshot(Path.Combine(_dir, "swim-hint-classic.png"));
                Debug.Log($"{Tag}u={s.Update} shot swim-hint-classic.png");
                _shotQueued = true;
                return;
            }
            device = Devices[_device];
            if (!DrawnFor(ui, device) && ++_settle <= 6) return;
            string name = DeviceNames[_device];
            string block = Describe(ui, device, out bool ok);
            _blocksOk &= ok;
            Debug.Log($"{Tag}u={s.Update} device={name} {Placed(ui, _hintWindow)} {block}");
            Dump(ui, AreaOf(ui, _hintWindow), s.Update, _hintWindow);
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, $"swim-hint-{name}.png"));
            Debug.Log($"{Tag}u={s.Update} shot swim-hint-{name}.png");
            _shotQueued = true;
        }

        private bool ClassicReady(Ui ui) =>
            DrawnFor(ui, PromptDevice.Keyboard)
            && ui.Messages.KeyHintForTest(_hintWindow, out var badges, out _)
            && badges.Length == 2
            && badges[0].resolvedStyle.borderTopLeftRadius <= 0.1f;

        /// <summary>
        /// Whether the hint's badges already name this device's keys (Square, Cross): a switch is drawn an update
        /// later, and a picture taken sooner shows the device before.
        /// </summary>
        private bool DrawnFor(Ui ui, PromptDevice device) =>
            ui.Messages.KeyHintForTest(_hintWindow, out var badges, out _) && badges.Length == 2
            && badges[0].text == ButtonGlyphs.Label(GameButton.Square, device)
            && badges[1].text == ButtonGlyphs.Label(GameButton.Cross, device);

        /// <summary>Every key this check held is let go: the game gets the key-up, the player floats.</summary>
        private void Release()
        {
            if (GameHost.Instance is not { } host) return;
            foreach (int scan in new List<int>(_held.Keys)) Hold(host, scan, false);
        }

        /// <summary>
        /// Swim on 2 s, dive 1.2 s, rest, surface 1.2 s, rest, and again; confirm through dialogue and battle menus.
        /// </summary>
        private void Drive(GameHost host, Snapshot s, double now)
        {
            bool ready = s.World.PlayerControl && !s.World.MapLoading && !s.World.MapChange;
            if (!ready)
            {
                Hold(host, Up, false);
                Hold(host, Dive, false);
                Hold(host, Surface, false);
                if (s.World.PlayerControl || s.World.MapLoading || s.World.MapChange) return;
                if (now >= _nextTap && SelfTestInput.TapIfIdle(host, Confirm, 2)) _nextTap = now + 0.8;
                return;
            }
            if (now < _phaseUntil) return;
            int phase = _cycle++ % 5;
            Hold(host, Up, phase == 0);
            Hold(host, Dive, phase == 1);
            Hold(host, Surface, phase == 3);
            _phaseUntil = now + (phase == 0 ? 2.0 : 1.2);
            if (phase == 1 || phase == 3)
                Debug.Log($"{Tag}u={s.Update} {(phase == 1 ? "dive" : "surface")} key held 1.2 s at {At(s)}");
        }

        private static string At(Snapshot s) =>
            PlayerAt(s, out var p) ? $"({p.x:F0},{p.y:F0},{p.z:F0})" : "(no player)";

        /// <summary>With the dump: the lower half's texts when they change; the scene every 2 s.</summary>
        private void LogLabels(Ui ui, Snapshot s, double now)
        {
            if (now - _lastDump < 0.5 || ui.OverlayRoot is not { } root) return;
            _lastDump = now;
            Rect full = root.worldBound;
            var area = new Rect(full.x, full.y + full.height * 0.5f, full.width, full.height * 0.5f);
            _labels.Clear();
            Labels(root, area, _labels);
            string text = _labels.ToString();
            if (text != _lastLabels)
            {
                _lastLabels = text;
                Debug.Log($"{Tag}u={s.Update} lower half labels:\n{text}");
            }
            if ((long)now % 2 == 0 && _statusAt != (long)now)
            {
                _statusAt = (long)now;
                Debug.Log($"{Tag}u={s.Update} control={s.World.PlayerControl} battle={s.World.Battle} " +
                    $"level={s.World.Level} at={At(s)} windows={s.Messages.Count}");
            }
        }
        private long _statusAt = -1;

        private static void Labels(VisualElement e, Rect area, StringBuilder into)
        {
            if (e.resolvedStyle.display == DisplayStyle.None || e.resolvedStyle.visibility == Visibility.Hidden
                || e.resolvedStyle.opacity <= 0.05f) return;
            Rect b = e.worldBound;
            if (b.width > 0 && b.height > 0 && area.Overlaps(b) && e is Label label && label.text.Length > 0)
                into.Append("  ").Append(R(b.x)).Append(',').Append(R(b.y)).Append(' ').Append(R(b.width))
                    .Append('x').Append(R(b.height)).Append(" \"").Append(Escaped(label.text)).Append("\"\n");
            for (int i = 0; i < e.childCount; i++) Labels(e[i], area, into);
        }

        private void Hold(GameHost host, int scan, bool down)
        {
            if (_held.TryGetValue(scan, out bool was) && was == down) return;
            _held[scan] = down;
            host.Game?.ScanInput(scan, down);
        }

        private static string Box(VisualElement e) =>
            $"({e.worldBound.x:F0},{e.worldBound.y:F0},{e.worldBound.width:F0}x{e.worldBound.height:F0})";

        /// <summary>The block as text, and whether it is this hint: Square then Cross, from one left edge.</summary>
        private string Describe(Ui ui, PromptDevice device, out bool ok)
        {
            ok = false;
            if (!ui.Messages.KeyHintForTest(_hintWindow, out var badges, out var words) || badges.Length != 2
                || words.Length != 2)
                return "key block: none";
            var text = new StringBuilder("key block: badges [");
            for (int i = 0; i < badges.Length; i++)
            {
                if (i > 0) text.Append(' ');
                text.Append('"').Append(badges[i].text).Append('"').Append(Box(badges[i]));
            }
            text.Append("] words [");
            for (int i = 0; i < words.Length; i++)
            {
                if (i > 0) text.Append(' ');
                text.Append('"').Append(words[i].text).Append('"').Append(Box(words[i]));
            }
            text.Append(']');
            var fill = words[0].parent?.Q<Label>(className: "message-fill");
            bool fillOk = fill != null && fill.resolvedStyle.display == DisplayStyle.Flex
                && fill.resolvedStyle.color.r > 0.9f && fill.resolvedStyle.color.g > 0.9f && fill.resolvedStyle.color.b > 0.9f;
            bool marginOk = ui.Messages.BoundsForTest(_hintWindow, out var panel, out var view)
                && view.x - panel.xMax >= 20f && view.x - panel.xMax <= 40f
                && view.y - panel.yMax >= 20f && view.y - panel.yMax <= 40f;
            text.Append(" fillOk=").Append(fillOk).Append(" marginOk=").Append(marginOk);
            ok = badges[0].text == ButtonGlyphs.Label(GameButton.Square, device)
                && badges[1].text == ButtonGlyphs.Label(GameButton.Cross, device)
                && LeftAligned(badges) && LeftAligned(words)
                && words[0].worldBound.xMin >= badges[0].worldBound.xMax
                && badges[1].worldBound.yMin >= badges[0].worldBound.yMax - 1f
                && fillOk && marginOk;
            return text.ToString();
        }

        private static bool LeftAligned(Label[] labels)
        {
            for (int i = 1; i < labels.Length; i++)
                if (Mathf.Abs(labels[i].worldBound.xMin - labels[0].worldBound.xMin) > 1f) return false;
            return true;
        }

        private static string Placed(Ui ui, int window)
        {
            if (!ui.Messages.BoundsForTest(window, out var panel, out var view)) return "panel=none";
            return string.Format(CultureInfo.InvariantCulture, PanelFormat,
                panel.x, panel.y, panel.width, panel.height, view.x, view.y);
        }

        /// <summary>The window's panel rect, a little grown (the dump lists what is drawn inside).</summary>
        private static Rect AreaOf(Ui ui, int window)
        {
            if (!ui.Messages.BoundsForTest(window, out var panel, out _)) return default;
            return new Rect(panel.x - 8, panel.y - 8, panel.width + 16, panel.height + 16);
        }

        /// <summary>One line: line breaks as \n, tabs as \t (a plain text's pen codes become tabs).</summary>
        private static string Escaped(string text) => text.Replace("\n", "\\n").Replace("\t", "\\t");

        private static string R(float v) => v.ToString("F0", CultureInfo.InvariantCulture);

        private static bool PlayerAt(Snapshot s, out Vector3 at)
        {
            foreach (var a in s.Actors)
                if (a.Player)
                {
                    at = GameStateView.FieldPoint(new Vector3(a.Position[0], a.Position[1], a.Position[2]));
                    return true;
                }
            at = default;
            return false;
        }

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            Release();
            string line = $"ffx selftest: swim-hint {(ok ? "PASS" : "FAIL")}: {detail} (pictures in {_dir})";
            if (ok) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Quit(ok));
        }

        private static IEnumerator Quit(bool ok)
        {
            yield return new WaitForSecondsRealtime(1.5f);
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
