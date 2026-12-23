// FFXU (lane B530, lua-eval): the player side of `tools/lua.sh`. A dev-build-only, flag-only
// file-pair channel in the run folder: the client renames req.json into place (mode 0600), this
// component polls it once a frame in LateUpdate, runs the chunk on the main thread in a fresh
// throwaway mod sandbox (see ModHost.Eval.cs), and writes resp-<id>.json the same way. A call
// takes one slice a frame, so a waiting script never holds a frame (the game's input, room loads
// and drawing go on under it). No component at all unless --lua-eval was passed in a dev build,
// so the cost when off is exactly zero; a release build compiles the install out (FFXU_RELEASE),
// as --battle-win (B310) does, and a test pins that. Bounded: --lua-eval-idle=SEC quits the
// player (SelfTestExit.Quit, the only allowed quit path) after SEC seconds without a request,
// and a {"cmd":"quit"} request ends it now.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Interop;
using FFXU.Runtime;
using MoonSharp.Interpreter;
using UnityEngine;
using UnityEngine.InputSystem;
using ScreenCapture = UnityEngine.ScreenCapture;

namespace FFXU.Modding
{
    /// <summary>
    /// The request/response JSON shapes, and how the request file is taken. Parsing is
    /// hand-rolled (no JsonUtility dependency on nested code strings): the client sends one
    /// flat object; the reply is already-JSON parts.
    /// </summary>
    public static class LuaEvalFiles
    {
        /// <summary>Largest request read (the script is the bulk of one): a bigger file is deleted unread.</summary>
        public const int MaxRequestBytes = 4 << 20;

        internal sealed class Request
        {
            public string Id = "";
            public string Code = "";
            public string Session = "";
            public double BudgetMs;
            public double TimeoutMs;
            public string Cmd = "";
        }

        /// <summary>
        /// A reply file's name is built from the request id, so it is letters, digits, '-' and '_'
        /// only: nothing that could name a file outside the channel folder.
        /// </summary>
        public static bool ValidId(string id)
        {
            if (id == null || id.Length == 0 || id.Length > 64) return false;
            foreach (char c in id)
            {
                bool ok = c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-' || c == '_';
                if (!ok) return false;
            }
            return true;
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

        /// <summary>
        /// Takes the request file <paramref name="path"/>: it is removed the moment it has been
        /// read, so a request runs once whatever follows (a chunk that does not parse, a game
        /// that has not started). Unread when it is not a plain file of a sane size: a symlink is
        /// deleted, never followed; so is a file over 4 MiB (the size is checked on the open file,
        /// so nothing bigger is ever read in). Null when there is nothing to run. <paramref
        /// name="broken"/> is set when the file could not be removed after it was read: left
        /// there it would run again every frame, so the caller takes no request at all from then on.
        /// </summary>
        public static string TakeRequest(string path, ref bool broken, Action<string> warn)
        {
            try
            {
                if (EvalChannelFiles.IsSymlink(path))
                {
                    bool gone = true;
                    try { File.Delete(path); } // the link itself, whatever it points at
                    catch (IOException) { gone = false; }
                    catch (UnauthorizedAccessException) { gone = false; }
                    warn(Path.GetFileName(path) + " was a symlink: " + (gone ? "deleted unread" : "it cannot be removed: the channel stops here"));
                    if (!gone) broken = true;
                    return null;
                }
                if (!File.Exists(path)) return null;
                bool tooBig;
                string json = "";
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    tooBig = stream.Length > MaxRequestBytes;
                    if (!tooBig)
                    {
                        var bytes = new byte[(int)stream.Length];
                        int at = 0;
                        while (at < bytes.Length)
                        {
                            int n = stream.Read(bytes, at, bytes.Length - at);
                            if (n <= 0) break;
                            at += n;
                        }
                        json = Encoding.UTF8.GetString(bytes, 0, at);
                    }
                }
                if (tooBig)
                {
                    warn("a request over 4 MiB was dropped unread");
                    TryTake(path, ref broken, warn, "after its size was checked");
                    return null;
                }
                TryTake(path, ref broken, warn, "after it was read"); // after the close: Windows lets a closed file go
                return json;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private static void TryTake(string path, ref bool broken, Action<string> warn, string when)
        {
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                broken = true;
                warn(Path.GetFileName(path) + " could not be removed " + when + " (" + e.GetType().Name + "): the channel stops here");
            }
        }

        /// <summary>
        /// Removes <paramref name="path"/> if it is there: a file, or a link itself, whole or dangling (a
        /// stale one under a reply's temporary name would otherwise turn that reply away for good).
        /// One that cannot be removed is left alone.
        /// </summary>
        public static void TryDelete(string path)
        {
            try { File.Delete(path); } // nothing there is fine; a directory is never removed (refused, caught)
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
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
        private double _sweepAt;
        /// <summary>The call in flight: one slice a frame until it is done.</summary>
        private EvalCall? _active;
        /// <summary>True once the channel proved unusable (a request that could not be taken away): no more are read.</summary>
        private bool _broken;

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
            // The channel folder itself must be a real directory of this run: never a link planted
            // there to send the chmod, the ready file and the replies somewhere else.
            if (EvalChannelFiles.IsSymlink(_dir))
            {
                Debug.LogWarning("ffx lua-eval: the channel folder is a symlink: the channel stays off");
                _broken = true;
                enabled = false;
                return;
            }
            Directory.CreateDirectory(_dir);
            EvalChannelFiles.Chmod(_dir, 0x1C0); // 0700: this user only
            _req = Path.Combine(_dir, "req.json");
            _idleSeconds = GameSettings.Int("lua-eval-idle", 0);
            _lastActivity = Time.realtimeSinceStartupAsDouble;
            _sweepAt = _lastActivity + 60;
            // Nothing of a previous player in this folder: its request, its replies, its half-written files.
            Sweep(TimeSpan.Zero);
            WriteAtomic(Path.Combine(_dir, "ready.json"),
                "{\"ok\":true,\"serve\":\"lua-eval\",\"pid\":" + System.Diagnostics.Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture) + "}");
        }

        private void LateUpdate()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (_active != null)
            {
                Pump(now);
                if (_active != null) return;
            }
            if (_idleSeconds > 0 && now - _lastActivity > _idleSeconds)
            {
                SelfTestExit.Quit(0);
                return;
            }
            if (now >= _sweepAt)
            {
                _sweepAt = now + 60;
                Sweep(TimeSpan.FromMinutes(10));
            }
            if (_broken) return; // the call in flight was let to finish; nothing new is taken
            string? json = ReadRequest();
            if (json == null) return;
            _lastActivity = now;
            var req = LuaEvalFiles.Parse(json);
            if (req == null)
            {
                // Nothing to answer: its id is not known to be right, so no reply is named after it.
                Debug.LogWarning("ffx lua-eval: a request that did not parse was dropped");
                return;
            }
            if (req.Cmd.Length != 0)
            {
                HandleCommand(req);
                return;
            }
            if (!LuaEvalFiles.ValidId(req.Id))
            {
                Debug.LogWarning("ffx lua-eval: a request without a valid id was dropped");
                return;
            }
            RunRequest(req, now);
        }

        /// <summary>This run's req.json through <see cref="LuaEvalFiles.TakeRequest"/>.</summary>
        private string? ReadRequest()
        {
            bool broken = _broken;
            string? json = LuaEvalFiles.TakeRequest(_req, ref broken, line => Debug.LogWarning("ffx lua-eval: " + line));
            _broken = broken;
            return json;
        }

        private void HandleCommand(LuaEvalFiles.Request req)
        {
            if (req.Cmd != "quit")
            {
                // The reply is bounded like any other: the command's name is the request's own text.
                if (LuaEvalFiles.ValidId(req.Id))
                    WriteAtomic(RespPath(req.Id), EvalJson.WrapError("eval: unknown cmd '" + EvalJson.Cut(req.Cmd, 256) + "'",
                        "eval: unknown cmd", new List<string>(), 0, 0));
                return;
            }
            // A call that is still waiting ends now with the reason; the player then quits.
            if (_active != null)
            {
                _session?.Abort(_active, "eval: the session was stopped while this call was waiting");
                WriteAtomic(RespPath(_active.Id), Reply(_active.Result));
                _active = null;
            }
            WriteAtomic(RespPath("quit"), "{\"ok\":true,\"value\":null,\"log\":[],\"frames\":0,\"ms\":0}");
            SelfTestExit.Quit(0);
        }

        private string RespPath(string id) => Path.Combine(_dir, "resp-" + id + ".json");

        private static string Reply(EvalResult r) =>
            r.Ok ? EvalJson.WrapValue(r.ValueJson, r.Log, r.Frames, r.Ms, r.OverMs)
                  : EvalJson.WrapError(r.Error, r.Traceback, r.Log, r.Frames, r.Ms, r.OverMs);

        private EvalSession Session()
        {
            if (_session != null) return _session;
            var runtime = ModRuntime.Instance;
            if (runtime?.Host == null) throw new InvalidOperationException("lua-eval: the mod runtime is not up yet");
            // An eval session runs with the mod loader off, so no running mod asks for any API: the
            // state reads an eval script may need run for it instead (never the tick-time features).
            runtime.EvalWanted = true;
            var hooks = new EvalDevHooks
            {
                Warp = (map, entrance) => runtime.RequestWarp(map, entrance),
                // Through FFXU.Runtime's gate, as a self-test does: FFXU.Modding never calls
                // FfxGame.RequestBattleWin itself (BattleUiTests.BattleWinGateHasNoDirectImport...).
                WinBattle = () =>
                {
                    var host = GameHost.Instance;
                    if (host?.Game == null) return "the game is not running";
                    return BattleWinShortcut.RequestBattleWinForEval(host)
                        ? null : "the game's own refusal (battle-win is dev-only): " + Refusal(host.Game, "not now");
                },
                Speed = speed => runtime.RequestSpeed(speed),
                Pause = on => runtime.RequestPause(this, on),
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
                // the Esc menu opens on FFXU's own key, which no game scan code (tap) presses
                Menu = on =>
                {
                    var host = GameHost.Instance;
                    if (host is not { Started: true, Game: { } game } || Runtime.UI.Ui.Instance?.Pause is not { } menu) return "the game is not running";
                    if (menu.Blocking == on) return null;
                    if (!on) { menu.Resume(); return menu.Blocking ? "the menu did not close" : null; }
                    if (Runtime.UI.PcMenuRouting.Route(host.View.Current, host.Captured) != Runtime.UI.EscapeRoute.OpenMenu) return "Escape does not open the menu here";
                    menu.Open(host, game, false);
                    return menu.Blocking ? null : "the menu is not ready yet";
                },
                Shot = name =>
                {
                    string safe = Path.GetFileName(string.IsNullOrEmpty(name) ? "eval.png" : name);
                    if (!safe.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) safe += ".png";
                    string path = Path.Combine(_dir, safe);
                    if (EvalChannelFiles.IsSymlink(path)) return "that path is a symlink: not written over";
                    try
                    {
                        // The player writes the picture itself, under the process's umask (it lands 0664):
                        // the file is made first, 0600 like every file of the channel, and written into.
                        LuaEvalFiles.TryDelete(path);
                        if (!EvalChannelFiles.WriteNew0600(path, Array.Empty<byte>())) return "the file could not be made";
                        ScreenCapture.CaptureScreenshot(path);
                        return null;
                    }
                    catch (Exception e) { return "screenshot failed: " + e.Message; }
                },
            };
            _memory = new EvalMemory(
                (addr, len) =>
                {
                    if (len == 0) return Array.Empty<byte>();
                    var game = GameHost.Instance?.Game;
                    if (game == null) throw new ScriptRuntimeException("ffxu.dev: the game is not running");
                    var buf = new byte[len];
                    // Native refuses a range whole (not mapped, outside the game image, no dev eval):
                    // -1 and the reason in LastError. Never zeros for bytes it could not read.
                    int n = game.EvalRead(addr, buf);
                    if (n != len)
                        throw new ScriptRuntimeException("ffxu.dev: " + (n < 0
                            ? Refusal(game, "the memory read was refused")
                            : "the memory read came back short (" + n + " of " + len + " bytes)"));
                    return buf;
                },
                (addr, data) =>
                {
                    var game = GameHost.Instance?.Game;
                    if (game == null) throw new ScriptRuntimeException("ffxu.dev: the game is not running");
                    // Queued for the game thread's next frame boundary (never written under a running
                    // update). The call yields for the outcome: EvalSession takes it next slice.
                    if (!game.EvalWrite(addr, data))
                        throw new ScriptRuntimeException("ffxu.dev: " + Refusal(game, "the memory write was refused"));
                });
            _session = new EvalSession(runtime.Host, _memory)
            {
                Hooks = hooks,
                // The outcome waits in the eval's own slot; ffxu_request_results is not touched (B456's rule).
                TakeWriteResult = () => GameHost.Instance?.Game?.EvalWriteResult() ?? "",
            };
            return _session;
        }

        private static string Refusal(FfxGame game, string whenEmpty) =>
            string.IsNullOrEmpty(game.LastError) ? whenEmpty : game.LastError;

        /// <summary>Starts a call and runs its first slice in this very frame.</summary>
        private void RunRequest(LuaEvalFiles.Request req, double now)
        {
            string path = RespPath(req.Id);
            if (GameHost.Instance is not { Started: true })
            {
                WriteAtomic(path, EvalJson.WrapError("eval: the game has not started yet (ask again once the title is up)",
                    "eval: the game has not started yet", new List<string>(), 0, 0));
                return;
            }
            try
            {
                var session = Session();
                ModRuntime.Instance!.ReadStateForEval();
                _active = session.Begin(req.Code,
                    req.BudgetMs > 0 ? req.BudgetMs : ModHost.EvalDefaultBudgetMs,
                    req.TimeoutMs > 0 ? req.TimeoutMs : ModHost.EvalDefaultTimeoutMs,
                    0, string.IsNullOrEmpty(req.Session) ? null : req.Session, req.Id);
                Pump(now);
            }
            catch (Exception e)
            {
                // Not the script's doing (the host's): its message and stack go back whole up to the caps.
                _active = null;
                WriteAtomic(path, HostError(e, new List<string>(), 0, 0));
            }
        }

        /// <summary>An unexpected host exception as a reply: bounded like a script's error and traceback.</summary>
        private static string HostError(Exception e, IReadOnlyList<string> log, int frames, double ms) =>
            EvalJson.WrapError(EvalJson.Cut(e.GetType().Name + ": " + e.Message, EvalSession.MaxErrorChars),
                EvalJson.Cut(e.ToString(), EvalSession.MaxTraceChars), log, frames, ms);

        /// <summary>
        /// One slice of the call in flight. Before each later slice the host state is read again,
        /// so the script sees this frame's game (a press it queued, a room that loaded). Nothing
        /// here waits: an unfinished call returns until the next frame, and the wall-clock
        /// timeout (inside the call) is what ends an endless wait.
        /// </summary>
        private void Pump(double now)
        {
            _lastActivity = now;
            var call = _active!;
            try
            {
                if (call.Frames > 0) ModRuntime.Instance!.ReadStateForEval();
                _session!.Step(call);
                if (!call.Done) return;
                WriteAtomic(RespPath(call.Id), Reply(call.Result));
            }
            catch (Exception e)
            {
                // Not expected (Step catches its own): the call is over whatever it was doing.
                _session?.Abort(call, e.GetType().Name + ": " + e.Message);
                WriteAtomic(RespPath(call.Id), HostError(e, call.Result.Log, call.Frames, call.Result.Ms));
            }
            finally { if (call.Done) _active = null; }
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

        /// <summary>
        /// The channel folder holds only what is in use: replies and half-written files older than
        /// <paramref name="age"/> are removed (the client takes its reply and deletes it; this is
        /// for the ones nobody came for).
        /// </summary>
        private void Sweep(TimeSpan age)
        {
            try
            {
                DateTime before = DateTime.UtcNow - age;
                // A snapshot: files go while this runs (never an enumeration over a changing folder).
                foreach (string path in Directory.GetFiles(_dir))
                {
                    string name = Path.GetFileName(path);
                    if (!(name.StartsWith("resp-", StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal))
                        && !name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                    if (File.GetLastWriteTimeUtc(path) > before) continue;
                    LuaEvalFiles.TryDelete(path);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>
        /// Writes a sibling tmp file (new, 0600 from its first byte) full, then renames it over the
        /// final name: a reader sees the whole reply or none.
        /// </summary>
        private void WriteAtomic(string finalPath, string body)
        {
            string tmp = finalPath + ".tmp";
            LuaEvalFiles.TryDelete(tmp);
            byte[] bytes = Encoding.UTF8.GetBytes(body);
            if (!EvalChannelFiles.WriteNew0600(tmp, bytes))
            {
                // No libc (another desktop OS): .NET's create-new, then the mode.
                using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    stream.Write(bytes, 0, bytes.Length);
                EvalChannelFiles.Chmod(tmp, 0x180); // 0600
            }
            LuaEvalFiles.TryDelete(finalPath);
            File.Move(tmp, finalPath);
        }
    }
}
