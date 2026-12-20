// FFXU (lane B294, dialogue-pages): every page of every message window, how long it stayed up and what closed it.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Api;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-msg-pages --devsave=N --language=en --assume-focus [--pages-read-ms=MS] [--pages-seconds=S]
    /// [--pages-talk=W1,W2,...|all [--pages-talk-max=64]] [--pages-min-ms=MS] [--msg-trace]</c> (lane B294; the
    /// <c>--pages-mark-dir=DIR</c> of lane B461 keeps a clip of the next-page mark's fade; the
    /// owner, 2026-12-13, Calm Lands at ×2: "show half then when I confirm to continue it shows the next one briefly
    /// and closes it ... only on screen for like 200ms"). It plays from the save and, with <c>--pages-talk</c>, talks
    /// to each listed worker in turn (<c>all</c>: 0 to <c>--pages-talk-max</c> - 1), the next once the last talk is
    /// over. For each message window it logs every page FFXU's message view shows (<c>ffxu_message_text</c>), with
    /// the real seconds and game updates it stayed up and the Confirm presses sent while it was up:
    /// <c>ffx msg-pages: PAGE w=1 n=2 shown=0.183s upd=11 presses=0 byPress=True more=False speed=2.00 ...</c>.
    /// It presses Confirm once a page has been up <c>--pages-read-ms</c> (1500) real milliseconds, as a reader does.
    /// A page that was opened by our Confirm and went away in under <c>--pages-min-ms</c> (1000) with no press of ours
    /// is a FAST page; for a voiced line closed by its voice ending, the threshold is its ×1 voice time (updates/30,
    /// capped at 4 s) divided by the game speed, minus <see cref="VoiceJitterSeconds"/>, instead of
    /// <c>--pages-min-ms</c> (lanes B307, B582: the voice plays sped up, so the line ends sped up too). A page with
    /// another after it (<c>{01}</c>) that went away because the window closed is SKIPPED (the pages after it were
    /// never shown). The run fails on either. Ends after <c>--pages-seconds</c> (180) or 8 s of player control after
    /// the last talk; fails after 30 s without a page change or a talk.
    /// </summary>
    internal sealed class MsgPagesTest : MonoBehaviour
    {
        private const int ConfirmScan = 0x1c;
        /// <summary>
        /// Tolerance between Unity's <c>LateUpdate</c> wall clock and native's voice-end clock (~2.5 updates at 30 Hz).
        /// </summary>
        internal const double VoiceJitterSeconds = 0.08;

        private sealed class Page
        {
            public int Index;
            public string Text = "";
            public double OpenedAt;
            public uint OpenedUpdate;
            public int Presses;
            public bool OpenedByPress;
            public bool More;
            public bool SawVoice;
            public double VoiceX1Seconds;
        }

        /// <summary>
        /// Lane B311: resolves a closing page's voiced ×1 duration in seconds when <c>voice_x1_ms(w, closed=false)</c>
        /// returns <c>-1</c> for an inactive slot.
        /// <list type="bullet">
        /// <item>If already captured while open (<paramref name="knownSeconds"/> &gt; 0), keeps it.</item>
        /// <item>On <paramref name="nextPage"/>, reads <c>closed=true</c> (<c>last_closed</c>).</item>
        /// <item>On window close, reads the active slot (<c>closed=false</c>) first (state-4 close animation); only if
        /// that returns <c>-1</c> (slot already deactivated) AND <paramref name="sawVoice"/> was observed while open
        /// does it fall back to <c>closed=true</c>, so an unvoiced window never reads a stale prior voiced line.</item>
        /// </list>
        /// </summary>
        internal static double ResolveClosedVoiceX1Seconds(
            double knownSeconds, bool sawVoice, bool nextPage, Func<bool, int> queryMs)
        {
            if (knownSeconds > 0.0) return knownSeconds;
            if (nextPage)
            {
                int vms = queryMs(true);
                return vms > 0 ? vms / 1000.0 : 0.0;
            }
            int activeMs = queryMs(false);
            if (activeMs > 0) return activeMs / 1000.0;
            if (activeMs < 0 && sawVoice)
            {
                int closedMs = queryMs(true);
                if (closedMs > 0) return closedMs / 1000.0;
            }
            return 0.0;
        }

        private static void PollVoice(Interop.FfxGame game, uint window, Page page)
        {
            if (page.VoiceX1Seconds > 0.0) return;
            int vms = game.MessageVoiceX1Ms(window, closed: false);
            if (vms >= 0) page.SawVoice = true;
            if (vms > 0) page.VoiceX1Seconds = vms / 1000.0;
        }

        /// <summary>
        /// Lane B307: judges whether a closed page went away too fast.
        /// <list type="bullet">
        /// <item>A page with a Confirm press of ours (<paramref name="presses"/> &gt; 0) is never FAST.</item>
        /// <item>A voiced line closed by its voice ending (<paramref name="voiceX1Seconds"/> &gt; 0, from native's
        /// <c>voice_end_ticks / 30</c>, capped at 4 s) is compared against its ×1 duration divided by
        /// <paramref name="speed"/> (at least 1), minus <see cref="VoiceJitterSeconds"/>, instead of
        /// <c>--pages-min-ms</c>. Lane B582: the voice plays sped up (B24) and the line now ends with it, so "Tidus:
        /// Yeah!" (0.60 s at ×1) PASSES at 0.30 s on ×2 and still FAILS as FAST if it closes well before its voice
        /// could have ended.</item>
        /// <item>An unvoiced page (<paramref name="voiceX1Seconds"/> &lt;= 0) keeps the B294 rule: FAST when opened by
        /// our Confirm and closed in under <paramref name="minSeconds"/> with no press.</item>
        /// </list>
        /// </summary>
        internal static bool IsFastPage(
            bool openedByPress, int presses, double shownSeconds, double minSeconds, double voiceX1Seconds,
            double speed)
        {
            if (presses > 0) return false;
            if (voiceX1Seconds > 0.0)
                return shownSeconds < voiceX1Seconds / Math.Max(1.0, speed) - VoiceJitterSeconds;
            return openedByPress && shownSeconds < minSeconds;
        }

        private readonly Dictionary<uint, Page> _open = new();
        private readonly Dictionary<uint, int> _pageCount = new();
        private readonly SelfTestProgress _stall = new("MsgPages", 30.0);
        private double _readSeconds = 1.5, _minSeconds = 1.0, _endAt, _lastPress = -1, _controlSince = -1, _bootDeadline;
        private readonly List<int> _talks = new();
        private int _talkIdx, _pages, _fast, _skipped, _progress, _talkPages;
        private double _talkAt = -1, _lastActivity;
        private bool _done, _ready;
        // Lane B461 (--pages-mark-dir): the first page that says another follows is kept for a clip of its next-page mark
        private string? _markDir;
        private Page? _markPage;
        private int _pending, _markFrames;
        private const int MarkClipFrames = 96;
        private string _fastList = "", _skippedList = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-msg-pages")) new GameObject("MsgPages self-test").AddComponent<MsgPagesTest>();
        }

        private void Start()
        {
            _readSeconds = GameSettings.Int("pages-read-ms", 1500) / 1000.0;
            _minSeconds = GameSettings.Int("pages-min-ms", 1000) / 1000.0;
            string talk = GameSettings.Arg("pages-talk") ?? "";
            if (talk == "all") for (int w = 0; w < GameSettings.Int("pages-talk-max", 64); w++) _talks.Add(w);
            else
                foreach (var part in talk.Split(','))
                    if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out int w) && w >= 0) _talks.Add(w);
            double now = Time.realtimeSinceStartupAsDouble;
            _bootDeadline = now + 150.0;
            _endAt = double.MaxValue;
            // --pages-ui-scale=P (a percent or a factor): the Interface scale for the run, as --ui-scale gives other checks
            if (InterfaceScale.Parse(GameSettings.Arg("pages-ui-scale")) is float runScale) UserSettings.Current.UiScale = runScale;
            string? mark = GameSettings.Arg("pages-mark-dir");
            if (mark != null)
            {
                _markDir = System.IO.Path.IsPathRooted(mark) ? mark : System.IO.Path.Combine(Paths.Data, mark);
                System.IO.Directory.CreateDirectory(_markDir);
                Debug.Log($"ffx msg-pages: the next-page mark's clip goes to {_markDir} ({MarkClipFrames} frames at 60 fps)");
            }
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx msg-pages: start readMs={0:F0} minMs={1:F0} talk={2} skip={3}", _readSeconds * 1000, _minSeconds * 1000,
                string.Join(",", _talks), MessageSkip.Label(MessageSkip.Active)));
        }

        private void LateUpdate()
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (GameHost.Instance is not { Started: true, Game: { } game } host || host.View.Current is not { } s)
            {
                if (now > _bootDeadline) Finish(false, "the game never started");
                return;
            }
            if (!_ready)
            {
                if (now > _bootDeadline) { Finish(false, $"never left the title (map={s.World.Map})"); return; }
                if (s.World.Map == 0 || SelfTestProgress.IsTitleOrOpeningMap(s.World.Map) || s.World.MapLoading
                    || s.World.MapChange || s.World.SceneLoading) return;
                _ready = true;
                _endAt = now + GameSettings.Int("pages-seconds", 180);
                Debug.Log($"ffx msg-pages: ready map={s.World.Map} ({s.World.Level}) story={s.World.Story} event={s.World.Event} control={s.World.PlayerControl} speed={game.Speed:F2}");
            }
            if (_stall.Check(now, "pages", _progress, "the next message page"))
            { Finish(false, _stall.Message); return; }
            if (now > _endAt) { Finish(_fast == 0 && _skipped == 0 && _pages > 0, _pages == 0 ? "no message page was seen" : Summary()); return; }

            string lang = MessageView.LanguageCode(s.World.Language);
            var seen = new HashSet<uint>();
            for (int i = 0; i < s.Messages.Count; i++)
            {
                var m = s.Messages[i];
                if (m.State is not (1 or 2) || m.Text.Length == 0) continue;
                string text = game.MessageText(s.Update, m.Window, lang) ?? "";
                if ((text.Length == 0 || (!MessageView.HasMorePages(text) && MessageView.IsBlank(MessageView.Clean(text))))) continue;
                seen.Add(m.Window);
                _open.TryGetValue(m.Window, out var page);
                if (page != null && page.Text == text)
                {
                    PollVoice(game, m.Window, page);
                    // Lane B461: the first page that says another follows, once its window is open, is kept for a clip of
                    // the next-page mark's fade: a JPEG a frame from 0.4 s to 2.0 s after it opened
                    if (_markDir != null && page.More && m.State == 2 && (_markPage == null || ReferenceEquals(_markPage, page)))
                    {
                        _markPage = page;
                        double open = now - page.OpenedAt;
                        if (open >= 0.4 && _markFrames < MarkClipFrames)
                        {
                            if (_markFrames == 0) ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(_markDir, "mark.png"));
                            Picture(System.IO.Path.Combine(_markDir, $"{_markFrames++:0000}.jpg"));
                        }
                    }
                    // a reader's press once the page has been up long enough (and the window is open, not opening)
                    if (m.State == 2 && now - page.OpenedAt >= _readSeconds * (1 + page.Presses) && now - _lastPress > 0.3
                        && SelfTestInput.TapIfIdle(host, ConfirmScan, 2))
                    {
                        page.Presses++;
                        _lastPress = now;
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "ffx msg-pages: PRESS w={0} n={1} at={2:F3}s upd={3}", m.Window, page.Index, now - page.OpenedAt, s.Update));
                    }
                    continue;
                }
                if (page != null) Close(game, page, m.Window, now, s.Update, game.Speed, "next page");
                _pageCount.TryGetValue(m.Window, out int n);
                _pageCount[m.Window] = ++n;
                var opened = new Page
                {
                    Index = n, Text = text, OpenedAt = now, OpenedUpdate = s.Update,
                    OpenedByPress = _lastPress >= 0 && now - _lastPress < 1.0,
                    More = MessageView.HasMorePages(text),
                };
                PollVoice(game, m.Window, opened);
                _open[m.Window] = opened;
                _progress++;
                _talkPages++;
                _lastActivity = now;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx msg-pages: OPEN w={0} n={1} upd={2} byPress={3} more={4} state={5} flags=0x{6:x} speed={7:F2} event={8} text=\"{9}\"",
                    m.Window, n, s.Update, _open[m.Window].OpenedByPress, _open[m.Window].More, m.State, m.Flags, game.Speed,
                    s.World.Event, Preview(text)));
            }
            if (_open.Count > 0)
            {
                var gone = new List<uint>();
                foreach (var kv in _open) if (!seen.Contains(kv.Key)) gone.Add(kv.Key);
                foreach (var w in gone) { Close(game, _open[w], w, now, s.Update, game.Speed, "window closed"); _open.Remove(w); }
            }

            bool idle = s.World.PlayerControl && !s.World.Fading && _open.Count == 0;
            if (idle)
            {
                if (_controlSince < 0) _controlSince = now;
                // the next worker once the last talk is over (1 s of control) or opened nothing in 4 s
                bool talkOver = _talkAt < 0 || (now - _talkAt > 4.0 && now - _controlSince > 1.0 && now - _lastActivity > 1.0);
                if (_talkIdx < _talks.Count && talkOver)
                {
                    if (_talkAt >= 0)
                        Debug.Log($"ffx msg-pages: talk to worker {_talks[_talkIdx - 1]} done: {_talkPages} page(s)");
                    int w = _talks[_talkIdx++];
                    _talkAt = now;
                    _talkPages = 0;
                    _progress++;
                    Debug.Log($"ffx msg-pages: talk to worker {w}: {game.PickupTestTalk(w)}");
                    return;
                }
                bool talksDone = _talkIdx >= _talks.Count && (_talkAt < 0 || now - _talkAt > 4.0);
                if (talksDone && _pages > 0 && now - _controlSince > 8.0) { Finish(_fast == 0 && _skipped == 0, Summary()); return; }
                if (talksDone && _pages == 0 && now - _controlSince > 25.0) { Finish(false, "player control and no message page in 25 s"); return; }
            }
            else _controlSince = -1;
        }

        /// <summary>
        /// Lane B461: the frame as a JPEG for <c>--pages-mark-dir</c>, turned upright where the device's V starts at the
        /// top (Vulkan, Direct3D: the read-back's first row is then the screen's last), as FoliageSelfTest and BugReports
        /// turn theirs; written off the main thread, at most 24 pictures wait to be written.
        /// </summary>
        private void Picture(string file)
        {
            if (_pending >= 24) return;
            var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
            ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
            int w = rt.width, h = rt.height;
            bool flip = SystemInfo.graphicsUVStartsAtTop;
            _pending++;
            UnityEngine.Rendering.AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
            {
                RenderTexture.ReleaseTemporary(rt);
                if (request.hasError) { _pending--; return; }
                var data = new Unity.Collections.NativeArray<byte>(request.GetData<byte>(),
                    Unity.Collections.Allocator.Persistent);
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        var raw = data.ToArray();
                        int row = w * 4;
                        if (flip)
                            for (int y = 0; y < h / 2; y++)
                                for (int x = 0; x < row; x++)
                                {
                                    int a = y * row + x, b = (h - 1 - y) * row + x;
                                    (raw[a], raw[b]) = (raw[b], raw[a]);
                                }
                        System.IO.File.WriteAllBytes(file, ImageConversion.EncodeArrayToJPG(raw,
                            UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, 88));
                    }
                    finally { data.Dispose(); System.Threading.Interlocked.Decrement(ref _pending); }
                });
            });
        }

        private void Close(Interop.FfxGame game, Page page, uint window, double now, uint update, double speed, string why)
        {
            _pages++;
            _progress++;
            _lastActivity = now;
            double shown = now - page.OpenedAt;
            double voiceX1 = ResolveClosedVoiceX1Seconds(
                page.VoiceX1Seconds, page.SawVoice, why == "next page",
                closed => game.MessageVoiceX1Ms(window, closed));
            bool fast = IsFastPage(page.OpenedByPress, page.Presses, shown, _minSeconds, voiceX1, speed);
            // a page that says another follows ({01}) but the window closed: the pages after it were never shown
            bool skipped = page.More && why == "window closed";
            if (skipped)
            {
                _skipped++;
                _skippedList += string.Format(CultureInfo.InvariantCulture, " w{0}#{1}", window, page.Index);
            }
            if (fast)
            {
                _fast++;
                _fastList += string.Format(CultureInfo.InvariantCulture, " w{0}#{1}={2:F3}s", window, page.Index, shown);
            }
            string voiceTag = voiceX1 > 0
                ? string.Format(CultureInfo.InvariantCulture, " voiceX1={0:F3}s", voiceX1)
                : "";
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx msg-pages: PAGE w={0} n={1} shown={2:F3}s upd={3} presses={4} byPress={5} more={6} speed={7:F2}{8} end={9}{10} text=\"{11}\"",
                window, page.Index, shown, update - page.OpenedUpdate, page.Presses, page.OpenedByPress, page.More, speed, voiceTag, why,
                (fast ? " FAST" : "") + (skipped ? " SKIPPED" : ""), Preview(page.Text)));
        }

        private string Summary() => string.Format(CultureInfo.InvariantCulture, "{0} pages, {1} fast{2}, {3} skipped{4}", _pages,
            _fast, _fast > 0 ? ":" + _fastList : "", _skipped, _skipped > 0 ? ":" + _skippedList : "");

        private static string Preview(string text)
        {
            string t = text.Replace('\n', ' ').Replace('\r', ' ').Replace("\"", "'");
            return t.Length > 80 ? t.Substring(0, 80) : t;
        }

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            string line = $"ffx selftest: msg-pages {(ok ? "PASS" : "FAIL")}: {detail}";
            if (ok) Debug.Log(line); else Debug.LogError(line);
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
