// FFXU (lane B595, mp-net): live self-check of mod API 56 in a built player: a throwaway mod links to a relay on this
// machine, asks for the room list, makes a room and gets every byte value back. The EditMode tests run the same link
// under the editor's Mono; this shows sockets, WebSockets and TLS in the player itself, Mono and IL2CPP.
using System;
using System.Collections;
using System.IO;
using System.Linq;
using FFXU.Runtime;
using UnityEngine;

namespace FFXU.Modding
{
    /// <summary>
    /// <c>--selftest-net --net-relay=URL --allow-network-mods --mods [--selftest-timeout=S]</c>: PASS once the test mod
    /// has the room list and its own 256 bytes back. <c>--selftest-net=refused</c>, for a <c>wss://</c> peer with a
    /// certificate nobody signed: PASS when the link ends because of the certificate and never comes up. The relay is
    /// started outside (<c>tools/tests/net_relay_tests.sh --player</c>); an automated run takes a loopback one only.
    /// </summary>
    internal sealed class NetSelfTest : MonoBehaviour
    {
        private const string ModId = "net-check";
        private const string Main = @"
local link, why = ffxu.net.connect{ name = 'Net check' }
if not link then ffxu.log('refused: ' .. why) return end
local all = {}
for i = 0, 255 do all[#all + 1] = string.char(i) end
all = table.concat(all)
ffxu.on('net_state', function(state, why)
  ffxu.log('state ' .. state .. ' ' .. why)
  if state ~= 'up' then return end
  link:send('\2')                                -- ListRooms
  link:send('\3\3\0lua\0\0\4\2\0\0\0\0')         -- CreateRoom
end)
ffxu.on('frame', function()
  for _, body in ipairs(link:poll()) do
    local kind = body:unicode()
    if kind == 0x82 then ffxu.log('room list') end
    if kind == 0x83 then link:send('\6\1\255\255\255\255\0\0\1\0\0' .. all) end
    if kind == 0x89 then ffxu.log(body:sub(-256) == all and 'bytes same' or 'bytes differ') end
  end
end)
";

        private string _root = "";
        private bool _done, _refused;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            string how = GameSettings.Arg("selftest-net");
            if (!GameSettings.Flag("selftest-net") && how == null) return;
            var test = new GameObject("Net check").AddComponent<NetSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._refused = how == "refused";
            test._root = Path.Combine(Paths.Data, "selftest-net");
            string mods = Path.Combine(test._root, "mods"), bundled = Path.Combine(test._root, "bundled");
            try
            {
                if (Directory.Exists(test._root)) Directory.Delete(test._root, true);
                Directory.CreateDirectory(bundled);
                string mod = Path.Combine(mods, ModId);
                Directory.CreateDirectory(mod);
                File.WriteAllText(Path.Combine(mod, "mod.toml"),
                    $"id = \"{ModId}\"\nname = \"Net check\"\nversion = \"1.0.0\"\napi = 56\nnet = true\n");
                File.WriteAllText(Path.Combine(mod, "main.lua"), Main);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                test.Finish(false, "preparing the mod's folder: " + e.Message);
                return;
            }
            ModRuntime.FolderOverride = mods;
            ModRuntime.BundledOverride = bundled;
            ModRuntime.StoreOverride = Path.Combine(test._root, "stores");
        }

        private void Start()
        {
            if (_done) return;
            SelfTestSteps.Start(this, Run(), GameSettings.Int("selftest-timeout", 120), detail => Finish(false, detail + Heard()));
        }

        private IEnumerator Run()
        {
            if (_refused)
            {
                // the link gives up by itself after a few tries; no relay at all must not pass for a refused one
                while (!Said("state closed") && !Said("state up") && !Said("refused: ") && !Stopped()) yield return null;
                Finish(!Said("state up") && Lines().Any(line => line.StartsWith("state closed", StringComparison.Ordinal)
                    && line.Contains("certificate was refused")), "a certificate nobody signed" + Heard());
                yield break;
            }
            while (!Said("state ") && !Said("refused: ") && !Stopped()) yield return null;
            double since = Time.realtimeSinceStartupAsDouble;
            while (!(Said("room list") && Said("bytes ")) && !Said("refused: ") && !Said("state closed") && !Stopped()
                && Time.realtimeSinceStartupAsDouble - since < 20)
                yield return null;
            Finish(Said("room list") && Said("bytes same"), "a link in the player" + Heard());
        }

        private static bool Stopped() => ModRuntime.Instance?.Host?.Find(ModId) is { Running: false };

        private static string[] Lines() => ModRuntime.Instance == null ? Array.Empty<string>()
            : ModRuntime.Instance.Logs.Where(line => line.StartsWith(ModId + ": ", StringComparison.Ordinal))
                .Select(line => line.Substring(ModId.Length + 2)).ToArray();

        private static bool Said(string start) => Lines().Any(line => line.StartsWith(start, StringComparison.Ordinal));

        private static string Heard() => "; the mod said: " + string.Join(" | ", Lines());

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
#if ENABLE_IL2CPP
            const string backend = "IL2CPP";
#else
            const string backend = "Mono";
#endif
            Debug.Log($"ffx selftest net: {(ok ? "PASS" : "FAIL")} ({backend}; {detail})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
