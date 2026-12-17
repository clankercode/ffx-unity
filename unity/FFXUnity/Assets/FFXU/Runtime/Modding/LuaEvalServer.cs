// FFXU (lane B530, lua-eval): the player side of `tools/lua.sh`. A dev-build-only, flag-only
// file-pair channel in the run folder: the client writes req.json (tmp + rename, mode 0600),
// this component polls it once a frame in LateUpdate, runs the chunk once on the main thread at
// a frame boundary in a fresh throwaway mod sandbox (see ModHost.Eval.cs), and writes
// resp-<id>.json the same way. No component at all unless --lua-eval was passed in a dev build,
// so the cost when off is exactly zero; a release build compiles the install out (FFXU_RELEASE),
// as --battle-win (B310) does, and the test pins that. Bounded: --lua-eval-idle=SEC quits the
// player (SelfTestExit.Quit, the only allowed quit path) after SEC seconds without a request,
// and a {"cmd":"quit"} request ends it now.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using FFXU.Interop;
using FFXU.Runtime;
using UnityEngine;
using UnityEngine.InputSystem;
using ScreenCapture = UnityEngine.ScreenCapture;

namespace FFXU.Modding
{
    /// <summary>
    /// The request/response JSON shapes. Parsing is hand-rolled (no JsonUtility dependency on
    /// nested code strings): the client sends one flat object; the reply is already-JSON parts.
    /// </summary>
    internal static class LuaEvalFiles
    {
        internal sealed class Request
        {
            public string Id = "";
            public string Code = "";
            public string Session = "";
            public double BudgetMs;
            public double TimeoutMs;
            public string Cmd = "";
        }

        /// <summary>Reads a flat JSON object; unknown fields are skipped. Returns null on garbage.</summary>
        internal static Request? Parse(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            var r = new Request();
            int i = 0;
            SkipWs(json, ref i);
            if (i >= json.Length || json[i] != '{') return null;
            i++;
            while (i < json.Length)
            {
                SkipWs(json, ref i);
                if (i < json.Length && json[i] == '}') break;
                string? key = ReadString(json, ref i);
                if (key == null) return null;
                SkipWs(json, ref i);
                if (i >= json.Length || json[i] != ':') return null;
                i++;
                SkipWs(json, ref i);
                switch (key)
                {
                    case "id": r.Id = ReadString(json, ref i) ?? ""; break;
                    case "code": r.Code = ReadString(json, ref i) ?? ""; break;
                    case "session": r.Session = ReadString(json, ref i) ?? ""; break;
                    case "cmd": r.Cmd = ReadString(json, ref i) ?? ""; break;
                    case "budget":
                    case "timeout":
                        double n = ReadNumber(json, ref i);
                        if (key == "budget") r.BudgetMs = n; else r.TimeoutMs = n;
                        break;
                    default:
                        if (!SkipValue(json, ref i)) return null;
                        break;
                }
                SkipWs(json, ref i);
                if (i < json.Length && json[i] == ',') i++;
            }
            return r;
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r')) i++;
        }

        private static string? ReadString(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"') return null;
            var sb = new StringBuilder();
            i++;
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) return null;
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 > s.Length || !int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int cp)) return null;
                        sb.Append((char)cp);
                        i += 4;
                        break;
                    default: return null;
                }
            }
            return null;
        }

        private static double ReadNumber(string s, ref int i)
        {
            int start = i;
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.' || s[i] == '-' || s[i] == '+' || s[i] == 'e' || s[i] == 'E')) i++;
            return double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : 0;
        }

        private static bool SkipValue(string s, ref int i)
        {
            if (i >= s.Length) return false;
            char c = s[i];
            if (c == '"') return ReadString(s, ref i) != null;
            if (c == '{' || c == '[')
            {
                int depth = 0;
                bool inStr = false, esc = false;
                while (i < s.Length)
                {
                    char ch = s[i++];
                    if (inStr) { if (!esc && ch == '"') inStr = false; esc = ch == '\\' && !esc; continue; }
                    if (ch == '"') inStr = true;
                    else if (ch == '{' || ch == '[') depth++;
                    else if (ch == '}' || ch == ']') { if (--depth == 0) return true; }
                }
                return false;
            }
            while (i < s.Length && s[i] != ',' && s[i] != '}') i++;
            return true;
        }
    }

    /// <summary>
    /// The lua-eval player side. Installed only by <see cref="Install"/> when the gate passes;
    /// nothing in a release build or without the flag.
    /// </summary>
    [DefaultExecutionOrder(120)]
    internal sealed class LuaEvalServer : MonoBehaviour
    {
        private string _dir = "";
        private string _req = "";
        private EvalSession? _session;
        private EvalMemory? _memory;
        private readonly object _pauseOwner = new object();
        private double _lastActivity;
        private double _idleSeconds;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
#if FFXU_RELEASE && !UNITY_EDITOR
            // Compiled out in release, as --battle-win: no component, no channel, no cost.
            if (GameSettings.Flag("lua-eval"))
                Debug.LogWarning("ffx lua-eval: refused: lua-eval is for development builds only");
            return;
#else
            bool flag = GameSettings.Flag("lua-eval");
            if (!flag) return;
            string refusal = LuaEvalGate.Refusal(BuildFlavor.IsDev, flag);
            if (refusal.Length != 0) { Debug.LogWarning("ffx lua-eval: refused: " + refusal); return; }
            var go = new GameObject("FFXU lua-eval");
            DontDestroyOnLoad(go);
            go.AddComponent<LuaEvalServer>();
#endif
        }

        private void Awake()
        {
            _dir = Path.Combine(Paths.Data, "lua-eval");
            Directory.CreateDirectory(_dir);
            _req = Path.Combine(_dir, "req.json");
            _idleSeconds = GameSettings.Int("lua-eval-idle", 0);
            _lastActivity = Time.realtimeSinceStartupAsDouble;
            // Remove any stale request from a previous player in this folder.
            TryDelete(_req);
            WriteAtomic(Path.Combine(_dir, "ready.json"),
                "{\"ok\":true,\"serve\":\"lua-eval\",\"pid\":" + System.Diagnostics.Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture) + "}");
        }

        private void LateUpdate()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (_idleSeconds > 0 && now - _lastActivity > _idleSeconds)
            {
                SelfTestExit.Quit(0);
                return;
            }
            string? json = null;
            try { if (File.Exists(_req)) json = File.ReadAllText(_req); }
            catch (IOException) { return; }
            if (string.IsNullOrEmpty(json)) return;
            var req = LuaEvalFiles.Parse(json!);
            TryDelete(_req);
            _lastActivity = now;
            if (req == null) return;
            if (req.Cmd == "quit")
            {
                WriteAtomic(RespPath("quit"), "{\"ok\":true,\"value\":null,\"log\":[],\"frames\":0,\"ms\":0}");
                SelfTestExit.Quit(0);
                return;
            }
            if (string.IsNullOrEmpty(req.Id)) return;
            RunRequest(req);
        }

        private string RespPath(string id) => Path.Combine(_dir, "resp-" + id + ".json");

        private EvalSession Session()
        {
            if (_session != null) return _session;
            var runtime = ModRuntime.Instance;
            if (runtime?.Host == null) throw new InvalidOperationException("lua-eval: the mod runtime is not up yet");
            var hooks = new EvalDevHooks
            {
                Warp = (map, entrance) => runtime.RequestWarp(map, entrance),
                WinBattle = () =>
                {
                    var game = GameHost.Instance?.Game;
                    if (game == null) return "the game is not running";
                    return game.RequestBattleWin() ? null : "the game's own refusal (battle-win is dev-only): " + game.LastError;
                },
                Speed = speed => runtime.RequestSpeed(speed),
                Pause = on => runtime.RequestPause(_pauseOwner, on),
                Step = updates =>
                {
                    var game = GameHost.Instance?.Game;
                    if (game == null) return "the game is not running";
                    if (!game.IsPaused) return "step needs the game paused (ffxu.dev.pause(true) first)";
                    return game.Step(updates) ? null : "step requires pause: " + game.LastError;
                },
                Tap = keyName =>
                {
                    var host = GameHost.Instance;
                    if (host == null) return "the game is not running";
                    if (!TryParseKey(keyName, out int scan)) return "unknown key name '" + keyName + "' (try enter, escape, up, down, a..z)";
                    return SelfTestInput.TapIfIdle(host, scan, 2) ? null : "that key is already being tapped";
                },
                Shot = name =>
                {
                    string safe = Path.GetFileName(string.IsNullOrEmpty(name) ? "eval.png" : name);
                    if (!safe.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) safe += ".png";
                    try { ScreenCapture.CaptureScreenshot(Path.Combine(_dir, safe)); return null; }
                    catch (Exception e) { return "screenshot failed: " + e.Message; }
                },
            };
            _memory = new EvalMemory(
                (addr, len) =>
                {
                    var game = GameHost.Instance?.Game;
                    if (game == null) return Array.Empty<byte>();
                    var buf = new byte[len];
                    int n = game.EvalRead(addr, buf);
                    if (n <= 0) return Array.Empty<byte>();
                    if (n < len) Array.Resize(ref buf, n);
                    return buf;
                },
                (addr, data) =>
                {
                    var game = GameHost.Instance?.Game;
                    if (game == null) throw new InvalidOperationException("lua-eval: no game for a memory write");
                    // Old value first (for the log line), then the boundary write on the game thread.
                    var oldBuf = new byte[data.Length];
                    int on = game.EvalRead(addr, oldBuf);
                    if (!game.EvalWrite(addr, data))
                        throw new InvalidOperationException("lua-eval: the native write was refused (dev-eval not enabled?): " + game.LastError);
                    // Poll the boundary result for up to 200 ms (one frame in practice).
                    double deadline = Time.realtimeSinceStartupAsDouble + 0.2;
                    string outcome = "queued";
                    while (Time.realtimeSinceStartupAsDouble < deadline)
                    {
                        foreach (string line in game.RequestResults())
                            if (line.Contains("eval write")) outcome = line;
                        if (outcome != "queued" || on < 0) break;
                    }
                    Debug.Log("ffxu lua-eval: " + outcome + " old=" + Hex(oldBuf, on) + " new=" + Hex(data, data.Length));
                });
            _session = new EvalSession(runtime.Host, _memory) { Hooks = hooks };
            return _session;
        }

        private static string Hex(byte[] b, int n)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < Math.Min(n, b.Length) && i < 16; i++) sb.Append(b[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        private void RunRequest(LuaEvalFiles.Request req)
        {
            string reply;
            try
            {
                var session = Session();
                var runtime = ModRuntime.Instance!;
                runtime.ReadStateForEval();
                // One frame at a time between resumes (see stepFrame below).
                var result = session.Run(req.Code,
                    req.BudgetMs > 0 ? req.BudgetMs : ModHost.EvalDefaultBudgetMs,
                    req.TimeoutMs > 0 ? req.TimeoutMs : ModHost.EvalDefaultTimeoutMs,
                    frames: 0,
                    stepFrame: () =>
                    {
                        // Advance one frame: paused -> step the native game one update;
                        // running -> the native game thread advances while the main thread
                        // sleeps briefly (the snapshot refresh then sees the new update).
                        var gh = GameHost.Instance;
                        var g = gh?.Game;
                        if (g != null && g.IsPaused) g.Step(1);
                        else System.Threading.Thread.Sleep(8);
                        if (gh != null && g != null) gh.View.Refresh(g);
                        runtime.ReadStateForEval();
                    },
                    sessionName: string.IsNullOrEmpty(req.Session) ? null : req.Session);
                reply = result.Ok
                    ? EvalJson.WrapValue(result.ValueJson, result.Log, result.Frames, result.Ms)
                    : EvalJson.WrapError(result.Error, result.Traceback, result.Log, result.Frames, result.Ms);
            }
            catch (Exception e)
            {
                reply = EvalJson.WrapError(e.GetType().Name + ": " + e.Message, e.ToString(), new List<string>(), 0, 0);
            }
            WriteAtomic(RespPath(req.Id), reply);
        }

        private static bool TryParseKey(string name, out int scan)
        {
            scan = 0;
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.Trim();
            // Friendly names first.
            switch (n.ToLowerInvariant())
            {
                case "enter": case "return": case "confirm": scan = ScanCode.Of(Key.Enter) ?? 0; return scan != 0;
                case "escape": case "esc": case "cancel": scan = ScanCode.Of(Key.Escape) ?? 0; return scan != 0;
                case "up": scan = ScanCode.Of(Key.UpArrow) ?? 0; return scan != 0;
                case "down": scan = ScanCode.Of(Key.DownArrow) ?? 0; return scan != 0;
                case "left": scan = ScanCode.Of(Key.LeftArrow) ?? 0; return scan != 0;
                case "right": scan = ScanCode.Of(Key.RightArrow) ?? 0; return scan != 0;
                case "tab": scan = ScanCode.Of(Key.Tab) ?? 0; return scan != 0;
                case "space": scan = ScanCode.Of(Key.Space) ?? 0; return scan != 0;
            }
            if (Enum.TryParse(n, true, out Key key) && key != Key.None && ScanCode.Of(key) is int s) { scan = s; return true; }
            if (n.Length == 1 && char.IsLetter(n[0]) && Enum.TryParse(char.ToUpperInvariant(n[0]).ToString(), true, out Key letter) && ScanCode.Of(letter) is int ls) { scan = ls; return true; }
            return false;
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
        }

        /// <summary>Writes via a sibling tmp file then renames (atomic per filesystem), mode 0600.</summary>
        private void WriteAtomic(string finalPath, string body)
        {
            string tmp = finalPath + ".tmp";
            File.WriteAllText(tmp, body, new UTF8Encoding(false));
            Chmod0600(tmp);
            if (File.Exists(finalPath)) File.Delete(finalPath);
            File.Move(tmp, finalPath);
        }

        [DllImport("libc.so.6", EntryPoint = "chmod")]
        private static extern int NativeChmod(string path, uint mode);

        private static void Chmod0600(string path)
        {
            try { NativeChmod(path, 0x180); } catch (DllNotFoundException) { }
        }
    }
}
