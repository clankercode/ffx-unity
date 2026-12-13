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
    /// [--pages-talk=W] [--pages-min-ms=MS] [--msg-trace]</c> (lane B294; the owner, 2026-12-13, Calm Lands at ×2: "show
    /// half then when I confirm to continue it shows the next one briefly and closes it ... only on screen for like
    /// 200ms"). It plays from the save (with <c>--pages-talk</c> it first talks to worker W), and for each message
    /// window logs every page it draws, the page FFXU's message view shows (<c>ffxu_message_text</c>), with the real
    /// seconds and game updates it stayed up and the Confirm presses sent while it was up:
    /// <c>ffx msg-pages: PAGE w=1 n=2 open=... shown=0.183s upd=11 presses=0 more=False speed=2.00 text="..."</c>.
    /// It presses Confirm once a page has been up <c>--pages-read-ms</c> (1500) real milliseconds, as a reader does.
    /// A page that was opened by our Confirm and went away in under <c>--pages-min-ms</c> (1000) with no press of ours
    /// is a FAST page: the run fails on any. Ends after <c>--pages-seconds</c> (180) or 8 s of player control after a
    /// page; every step fails after 30 s without a page change.
    /// </summary>
    internal sealed class MsgPagesTest : MonoBehaviour
    {
        private const int ConfirmScan = 0x1c;

        private sealed class Page
        {
            public int Index;
            public string Text = "";
            public double OpenedAt;
            public uint OpenedUpdate;
            public int Presses;
            public bool OpenedByPress;
            public bool More;
        }

        private readonly Dictionary<uint, Page> _open = new();
        private readonly Dictionary<uint, int> _pageCount = new();
        private readonly SelfTestProgress _stall = new("MsgPages", 30.0);
        private double _readSeconds = 1.5, _minSeconds = 1.0, _endAt, _lastPress = -1, _controlSince = -1, _bootDeadline;
        private int _talk = -1, _pages, _fast, _progress;
        private bool _talked, _done, _ready;
        private string _fastList = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-msg-pages")) new GameObject("MsgPages self-test").AddComponent<MsgPagesTest>();
        }

        private void Start()
        {
            _readSeconds = GameSettings.Int("pages-read-ms", 1500) / 1000.0;
            _minSeconds = GameSettings.Int("pages-min-ms", 1000) / 1000.0;
            _talk = GameSettings.Int("pages-talk", -1);
            double now = Time.realtimeSinceStartupAsDouble;
            _bootDeadline = now + 150.0;
            _endAt = double.MaxValue;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx msg-pages: start readMs={0:F0} minMs={1:F0} talk={2} skip={3}", _readSeconds * 1000, _minSeconds * 1000,
                _talk, MessageSkip.Label(MessageSkip.Active)));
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
            if (now > _endAt) { Finish(_fast == 0 && _pages > 0, _pages == 0 ? "no message page was seen" : Summary()); return; }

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
                    // a reader's press once the page has been up long enough (and the window is open, not opening)
                    if (m.State == 2 && now - page.OpenedAt >= _readSeconds * (1 + page.Presses) && now - _lastPress > 0.3
                        && (m.Flags >> 8) == 0)
                    {
                        host.TapUpdates(ConfirmScan, 2);
                        page.Presses++;
                        _lastPress = now;
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "ffx msg-pages: PRESS w={0} n={1} at={2:F3}s upd={3}", m.Window, page.Index, now - page.OpenedAt, s.Update));
                    }
                    continue;
                }
                if (page != null) Close(page, m.Window, now, s.Update, game.Speed, "next page");
                _pageCount.TryGetValue(m.Window, out int n);
                _pageCount[m.Window] = ++n;
                _open[m.Window] = new Page
                {
                    Index = n, Text = text, OpenedAt = now, OpenedUpdate = s.Update,
                    OpenedByPress = _lastPress >= 0 && now - _lastPress < 1.0,
                    More = MessageView.HasMorePages(text),
                };
                _progress++;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx msg-pages: OPEN w={0} n={1} upd={2} byPress={3} more={4} state={5} flags=0x{6:x} speed={7:F2} event={8} text=\"{9}\"",
                    m.Window, n, s.Update, _open[m.Window].OpenedByPress, _open[m.Window].More, m.State, m.Flags, game.Speed,
                    s.World.Event, Preview(text)));
            }
            if (_open.Count > 0)
            {
                var gone = new List<uint>();
                foreach (var kv in _open) if (!seen.Contains(kv.Key)) gone.Add(kv.Key);
                foreach (var w in gone) { Close(_open[w], w, now, s.Update, game.Speed, "window closed"); _open.Remove(w); }
            }

            if (_talk >= 0 && !_talked && s.World.PlayerControl && !s.World.Fading && _open.Count == 0)
            {
                _talked = true;
                Debug.Log($"ffx msg-pages: talk to worker {_talk}: {game.PickupTestTalk(_talk)}");
                _progress++;
            }
            if (s.World.PlayerControl && _open.Count == 0 && (_talk < 0 || _talked))
            {
                if (_controlSince < 0) _controlSince = now;
                if (_pages > 0 && now - _controlSince > 8.0) { Finish(_fast == 0, Summary()); return; }
                if (_pages == 0 && now - _controlSince > 25.0) { Finish(false, "player control and no message page in 25 s"); return; }
            }
            else _controlSince = -1;
        }

        private void Close(Page page, uint window, double now, uint update, double speed, string why)
        {
            _pages++;
            _progress++;
            double shown = now - page.OpenedAt;
            bool fast = page.OpenedByPress && page.Presses == 0 && shown < _minSeconds;
            if (fast)
            {
                _fast++;
                _fastList += string.Format(CultureInfo.InvariantCulture, " w{0}#{1}={2:F3}s", window, page.Index, shown);
            }
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx msg-pages: PAGE w={0} n={1} shown={2:F3}s upd={3} presses={4} byPress={5} more={6} speed={7:F2} end={8}{9} text=\"{10}\"",
                window, page.Index, shown, update - page.OpenedUpdate, page.Presses, page.OpenedByPress, page.More, speed, why,
                fast ? " FAST" : "", Preview(page.Text)));
        }

        private string Summary() => string.Format(CultureInfo.InvariantCulture, "{0} pages, {1} fast{2}", _pages, _fast,
            _fast > 0 ? ":" + _fastList : "");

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
