// FFXU (lane B595, mp-net): ffxu.net as a mod sees it: connect, the link's methods and refusals, net_state, and what
// ends a link (close, stop, reload, off, the player's switch). A scripted relay first; the last tests run a mod against
// the real test relay (tools/tests/net_relay_tests.sh) and skip without it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using FFXU.Modding;
using FFXU.Modding.Net;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class ModNetApi56Tests
    {
        private sealed class Services : ModNetServices
        {
            public string Said => string.Join("\n", Logs);
        }

        private string _dir;
        private Services _services;
        private ModHost _host;
        private ModNetFakeDialer _dialer;
        private readonly List<NetLink> _links = new List<NetLink>();
        private NetHello _hello;
        private long _now;
        private double _clock;
        private readonly Dictionary<string, bool> _choice = new Dictionary<string, bool>();

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-b595-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _services = new Services();
            _dialer = new ModNetFakeDialer();
            _links.Clear();
            _choice.Clear();
            _now = 1000;
            _clock = 0;
            _host = new ModHost(_services, new ModState { Map = 7, Update = 1 }, id => _choice.TryGetValue(id, out bool on) ? on : (bool?)null, () => _clock);
            _host.NetOpen = (address, hello) =>
            {
                _hello = hello;
                _links.Add(new NetLink(_dialer, hello, () => _now, () => 0.5, false));
                return _links[_links.Count - 1];
            };
        }

        [TearDown]
        public void Clean()
        {
            _host.UnloadAll();
            _host.WaitNetEnd(ModNetTestRelay.LimitMs);
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private void Write(string lua, string id = "net-mod")
        {
            string folder = Path.Combine(_dir, id);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "mod.toml"), $"id = \"{id}\"\nname = \"{id}\"\nversion = \"1.0\"\napi = 56\nnet = true\n");
            File.WriteAllText(Path.Combine(folder, "main.lua"), lua);
        }

        private const string Say = "local function say(...) local t = {...} for i = 1, select('#', ...) do t[i] = tostring(t[i]) end ffxu.log(table.concat(t, ' ')) end\n";
        /// <summary>A mod that connects, and does <c>step(link)</c> on each update.</summary>
        private const string Connected = Say
            + "ffxu.on('net_state', function(s, why) say('state', s, why) end)\n"
            + "link = assert(ffxu.net.connect{ name = 'Tidus' })\n";

        private void Load(string lua) { Write(lua); _host.LoadAll(_dir); AssertRuns(); }
        private void AssertRuns() => Assert.That(_host.Find("net-mod").Running, Is.True, _host.Find("net-mod").Error);
        private NetLink Link => _links[_links.Count - 1];
        private void Up() { _dialer.Welcome(Link); _host.PollNet(); }
        private void Update() { _host.Fire(ModEvent.Update); AssertRuns(); }

        [Test]
        public void ConnectSendPollAndState()
        {
            Load(Say
                + "local link, why = ffxu.net.connect{ name = 'Y\u00fana', color = 0x11223344, features = 6 }\n"
                + "local s, i = link:state() say('first', s, i.player_id, why)\n"
                + "ffxu.on('net_state', function(state, w)\n"
                + "  local s, i = link:state() say('state', state, w, s, i.player_id, i.handle, i.features, i.boot, i.session, i.resumed, i.motd)\n"
                + "  say('sent', link:send('\\2\\0\\255\\128'))\n"
                + "end)\n"
                + "ffxu.on('update', function()\n"
                + "  local got = link:poll(2) say('got', #got)\n"
                + "  for _, b in ipairs(got) do say('body', b:unicode(1, -1)) end\n"
                + "  local st = link:stats() say('stats', st.sent, st.received, st.waiting, st.queued, st.queued_bytes, st.resumes, st.ping)\n"
                + "  say('now', link:now())\n"
                + "end)");
            Assert.That((_hello.Name, _hello.Color, _hello.Features), Is.EqualTo(("Y\u00fana", 0x11223344u, 6u)));
            Assert.That(_services.Logs, Does.Contain("first connecting 0 nil"));
            Up();
            Assert.That(_services.Logs, Does.Contain("state up connected up 7 Tidus#2 6 0000000000000063 1 false hi"));
            Assert.That(_services.Logs, Does.Contain("sent true"));
            _dialer.Say(Link, new byte[] { 0x89, 0, 255 }, new byte[] { 0x9E, 1 }, new byte[] { 0x82, 200 });
            Assert.That(_dialer.Last.Written.Last(b => b[0] == 2), Is.EqualTo(new byte[] { 2, 0, 255, 128 }));
            Update();
            Assert.That(_services.Logs, Does.Contain("got 2").And.Contain("body 137 0 255").And.Contain("body 158 1"));
            Assert.That(_services.Logs, Does.Contain("stats 1 3 1 1 4 0 nil").And.Contain("now 50000"));
            Update();
            Update();
            Assert.That(_services.Logs, Does.Contain("got 1").And.Contain("body 130 200").And.Contain("got 0"));
        }

        [Test]
        public void SendSaysWhyNot()
        {
            Load(Connected + "say('early', link:send('\\2'))\n"
                + "ffxu.on('update', function()\n"
                + "  for _, b in ipairs{ '', '\\1', '\\7', '\\13', '\\14', '\\15', '\\16', '\\17', '\\22', '\\26', '\\200' } do say('type', link:send(b)) end\n"
                + "  say('wide', link:send('\\2' .. '\u20ac'))\n"
                + "  local why repeat local ok ok, why = link:send('\\2') until not ok say('flood', why)\n"
                + "  say('close', link:close()) say('after', link:send('\\2')) say('state', (link:state()))\n"
                + "end)");
            Assert.That(_services.Logs, Does.Contain("early false offline"));
            Up();
            Update();
            Assert.That(_services.Logs.Count(l => l == "type false type"), Is.EqualTo(11));
            Assert.That(_services.Logs, Does.Contain("wide false bytes").And.Contain("flood false rate".Replace("false ", "")));
            Assert.That(_services.Logs, Does.Contain("close true").And.Contain("after false closed").And.Contain("state closed"));
            Link.Pump();
            Assert.That(_dialer.Last.Written.Last(), Is.EqualTo(new[] { NetType.Bye }));
            _host.PollNet();
            Assert.That(_services.Logs, Does.Contain("state closed closed by the mod"));
        }

        [Test]
        public void TheRelaysNameIsReadableAndNothingElseOfItsAddress()
        {
            _services.Saved = "wss://relay.example:8443/secret-t0ken";
            Load(Say + "say('relay', ffxu.net.relay()) say(pcall(function() ffxu.net.relay = 1 end))\n"
                + "ffxu.on('update', function() say('now', ffxu.net.relay()) end)");
            Assert.That(_services.Logs, Does.Contain("relay relay.example:8443"));
            Assert.That(_services.Said, Does.Not.Contain("t0ken").And.Not.Contain("wss:"));
            _services.Flag = "tcp://127.0.0.1:6";
            Update();
            Assert.That(_services.Logs, Does.Contain("now 127.0.0.1:6"), "the run's own relay");
            _services.Flag = "nonsense";
            Update();
            Assert.That(_services.Logs, Does.Contain("now false the relay address must start with tcp://, ws:// or wss://"));
            _services.Allowed = false;
            Update();
            Assert.That(_services.Logs, Does.Contain("now false " + ModHost.NetOff));
            Assert.That(_links, Is.Empty, "asking opens nothing");
        }

        [Test]
        public void ALinksRelayStaysItsOwnWhenThePlayerPicksAnother()
        {
            Load(Connected + "ffxu.on('update', function() say('relay', ffxu.net.relay()) end)\nffxu.on('frame', function() link:close() end)");
            Up();
            _services.Saved = "tcp://127.0.0.1:7";
            Update();
            Assert.That(_services.Logs.Last(), Is.EqualTo("relay 127.0.0.1:5"), "the link is still there");
            _host.Fire(ModEvent.Frame);
            Update();
            Assert.That(_services.Logs.Last(), Is.EqualTo("relay 127.0.0.1:7"), "what the next connect takes");
        }

        [Test]
        public void ABadCallIsAnErrorAndABadNameARefusal()
        {
            Load(Say + "say(ffxu.net.connect{}) say(ffxu.net.connect{ name = ('x'):rep(25) })\n"
                + "for _, o in ipairs{ { url = 'tcp://10.0.0.1' }, { name = 5 }, { name = 'a', color = -1 }, { name = 'a', features = 8 }, { name = 'a', features = 1.5 } } do\n"
                + "  say(pcall(ffxu.net.connect, o)) end\n"
                + "say(pcall(ffxu.net.connect, 'x'))");
            string said = _services.Said;
            Assert.That(said, Does.Contain("false the name is empty").And.Contain("false the name is over 24 characters"));
            Assert.That(said, Does.Contain("not 'url'").And.Contain("name must be a string").And.Contain("color must be").And.Contain("features must be"));
            Assert.That(_links, Is.Empty);
        }

        [Test]
        public void OneLinkAModAndNotTwoASecond()
        {
            Load(Connected + "say('second', ffxu.net.connect{ name = 'Tidus' })\n"
                + "ffxu.on('update', function() link:close() local l, w = ffxu.net.connect{ name = 'Tidus' } say('again', l and 'link' or l, w) end)");
            Assert.That(_services.Logs, Does.Contain("second false the mod has a link already"));
            Update();
            Assert.That(_services.Logs, Does.Contain("again false too soon after the last connect"));
            Assert.That(_links.Count, Is.EqualTo(1));
            _clock = 1;
            Update();
            Assert.That(_services.Logs, Does.Contain("again link nil"));
            Assert.That(_links.Count, Is.EqualTo(2));
        }

        [Test]
        public void TheLinkIsReadOnlyAndNeedsAColon()
        {
            Load(Connected + "say(pcall(function() link.send = 1 end)) say(pcall(function() return link.state() end))\n"
                + "say(pcall(function() ffxu.net.connect = 1 end)) say(pcall(function() return link.close({}) end))\n"
                + "local _, i = link:state() say(pcall(function() i.handle = 'x' end)) say(pcall(link.poll, link, 0))");
            string said = _services.Said;
            Assert.That(said, Does.Contain("link is read-only").And.Contain("call it with a colon, link:state(...)").And.Contain("ffxu.net is read-only"));
            Assert.That(said, Does.Contain("link:close: call it with a colon").And.Contain("link:state() is read-only").And.Contain("max must be 1 or more"));
            Assert.That(Link.Over, Is.False);
        }

        private void AssertBye(NetLink link)
        {
            Assert.That(link.Over, Is.True);
            link.Pump();
            Assert.That(_dialer.All[0].Written.Last(), Is.EqualTo(new[] { NetType.Bye }));
            Assert.That(_dialer.All[0].Finished, Is.True);
        }

        [Test]
        public void AFailingModsLinkSaysBye()
        {
            Load(Connected + "ffxu.on('update', function() error('broken') end)");
            Up();
            _host.Fire(ModEvent.Update);
            Assert.That(_host.Find("net-mod").Running, Is.False);
            AssertBye(_links[0]);
        }

        [Test]
        public void AReloadedModsLinkSaysByeAndTheNewOneConnects()
        {
            Load(Connected);
            Up();
            _host.Reload("net-mod");
            AssertRuns();
            AssertBye(_links[0]);
            Assert.That(_links.Count, Is.EqualTo(2));
            Assert.That(_links[1].Over, Is.False);
        }

        [Test]
        public void ASwitchedOffModsLinkSaysBye()
        {
            Load(Connected);
            Up();
            _choice["net-mod"] = false;
            _host.SetEnabled("net-mod", false);
            AssertBye(_links[0]);
        }

        [Test]
        public void TakingBackTheSwitchClosesEveryLink()
        {
            Load(Connected + "ffxu.on('update', function() say('send', link:send('\\2')) say(ffxu.net.connect{ name = 'Tidus' }) end)");
            Up();
            _services.Allowed = false;
            _host.PollNet();
            AssertBye(_links[0]);
            _host.PollNet();
            Assert.That(_services.Logs, Does.Contain("state closed " + ModHost.NetOff));
            _clock = 5;
            Update();
            Assert.That(_services.Logs, Does.Contain("send false closed").And.Contain("false " + ModHost.NetOff));
        }

        [Test]
        public void NetStateGoesToTheLinksOwnModOnly()
        {
            Write(Connected);
            Write(Say + "ffxu.on('net_state', function(s) say('other heard', s) end)", "other-mod");
            _host.LoadAll(_dir);
            Up();
            Assert.That(_services.Logs, Does.Contain("state up connected").And.Not.Contain("other heard up"));
        }

        [Test]
        public void AHandlerThatFailsInNetStateStopsItsModOnly()
        {
            Load(Say + "link = ffxu.net.connect{ name = 'Tidus' } ffxu.on('net_state', function() error('oops') end)");
            Up();
            Assert.That(_host.Find("net-mod").Running, Is.False);
            Assert.That(_host.Find("net-mod").Error, Does.Contain("net_state").And.Contain("oops"));
            AssertBye(_links[0]);
            _host.PollNet();
        }

        [Test]
        public void ALoopOnTheLinkIsStoppedByTheBudget()
        {
            Load(Connected + "ffxu.on('update', function() while true do link:poll() link:send('') link:state() end end)");
            Up();
            for (int i = 0; i < 5 && _host.Find("net-mod").Running; i++) _host.Fire(ModEvent.Update);
            Assert.That(_host.Find("net-mod").Running, Is.False);
            Assert.That(_host.Find("net-mod").Error, Does.Contain(ModHost.TookTooLong));
            AssertBye(_links[0]);
        }

        /// <summary>A mod stopped in the middle of its own code (it asked another mod's condition, which asked a failing one
        /// of its own) goes on to connect: a link of a stopped mod would live with nobody to poll or end it.</summary>
        [Test]
        public void AModThatHasStoppedOpensNoLink()
        {
            Write(Say + "ffxu.autobattle.register_condition('b_cond', function() ffxu.autobattle.eval_condition('a_cond') return true end)", "a-mod");
            Write(Say + "ffxu.autobattle.register_condition('a_cond', function() error('broken') end)\n"
                + "ffxu.on('update', function()\n"
                + "  ffxu.autobattle.eval_condition('b_cond')\n"
                + "  say('went on') say(ffxu.net.connect{ name = 'Tidus' }) say(ffxu.net.allowed())\n"
                + "end)");
            _host.LoadAll(_dir);
            AssertRuns();
            _host.Fire(ModEvent.Update);
            Assert.That(_host.Find("net-mod").Running, Is.False);
            Assert.That(_services.Logs, Does.Contain("went on"), _services.Said);
            Assert.That(_links, Is.Empty);
            Assert.That(_services.Logs.Count(l => l == "false " + ModHost.NetStopped), Is.EqualTo(2));
        }

        /// <summary>Off means off: a link that was away and still wants to say Bye must not dial again.</summary>
        [Test]
        public void TakingBackTheSwitchStopsALinkThatIsStillLeaving()
        {
            Load(Connected + "ffxu.on('update', function() link:close() end)");
            Up();
            var first = _dialer.Last;
            first.Events.Lost(first, "cut");
            Update();
            Link.Pump();
            Assert.That(_dialer.All.Count, Is.EqualTo(2), "it comes back to say Bye");
            _host.PollNet();
            Assert.That(_services.Logs, Does.Contain("state closed closed by the mod"));
            _services.Allowed = false;
            _host.PollNet();
            Link.Pump();
            Assert.That(_dialer.Last.Dropped, Is.True);
            _now += 10000;
            Link.Pump();
            Assert.That(_dialer.All.Count, Is.EqualTo(2));
        }

        [Test]
        public void ARelaysTextStaysOneLogLine()
        {
            Load(Connected);
            _dialer.Last.Events.Opened(_dialer.Last);
            Link.Pump();
            _dialer.Say(Link, new NetWriter(NetType.Error).U16(2).Str("no\nffx fake: line\u2028" + new string('x', 500)).Body());
            _host.PollNet();
            string line = _services.Logs.Single(l => l.StartsWith("net: closed", StringComparison.Ordinal));
            Assert.That(line, Does.Not.Contain("\n").And.Not.Contain("\u2028"));
            Assert.That(line.Length, Is.LessThan(230));
        }

        // ---- the real relay -----------------------------------------------------------------------------------------

        /// <summary>A mod in a room of the real relay: its own relayed bytes come back whole, the token is said nowhere,
        /// and unloading it says Bye.</summary>
        [TestCase("tcp")]
        [TestCase("ws")]
        public void TestRelayServesAMod(string scheme)
        {
            var address = ModNetTestRelay.Address(scheme);
            _services.Automated = true;
            _services.Flag = scheme == "tcp" ? "tcp://127.0.0.1:" + address.Port : "ws://127.0.0.1:" + address.Port + "/ffxmp";
            _host.NetOpen = NetLink.Open;
            Load(Connected + @"
local all = {} for i = 0, 255 do all[#all + 1] = string.char(i) end all = table.concat(all)
ffxu.on('update', function()
  if link:state() ~= 'up' then return end
  if not asked then asked = true
    say('list', link:send('\2')) say('room', link:send('\3\3\0lua\0\0\4\2\0\0\0\0'))
  end
  for _, b in ipairs(link:poll()) do
    local t = b:byte()
    say('type', t)
    if t == 0x83 then say('relay', link:send('\6\1\255\255\255\255\0\0\1\0\0' .. all)) end
    if t == 0x89 then say('same', b:sub(-256) == all, #b) end
  end
end)");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!_services.Said.Contains("same ") && clock.ElapsedMilliseconds < ModNetTestRelay.LimitMs)
            {
                _host.PollNet();
                Update();
                _clock += 0.02; // the log takes 50 lines a second
                Thread.Sleep(5);
            }
            Assert.That(_services.Logs, Does.Contain("same true 283").And.Contain("type 130").And.Contain("type 131"));
            Assert.That(_services.Said, Does.Not.Contain("127.0.0.1").And.Not.Contain(address.Port.ToString()));
            _host.UnloadAll();
            clock.Restart();
            _host.WaitNetEnd(ModNetTestRelay.LimitMs);
            Assert.That(clock.ElapsedMilliseconds, Is.LessThan(ModNetTestRelay.LimitMs));
        }
    }
}
