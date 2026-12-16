using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Modding
{
    /// <summary>
    /// <c>--selftest-number-ghost[=F,G,N[;F,G,N]] --devsave=N --battle=F,G,N --party=HEX16 --mods --assume-focus
    /// [--number-ghost-min=V] [--number-ghost-reload] [--number-ghost-shots=DIR]</c> (lane B472): two battles in one
    /// run. In the first the party strikes under AutoBattle (F4) and Supercharge (F2) until a number shows; the battle
    /// is then ended at once by a forced win while that number is on screen, as a battle ended by its script or a flee
    /// is. The second starts from the field with no party action in it, and the check watches its first seconds: the
    /// game's own number or a float of the bundled <c>boss-bars</c> mod shown there before anyone has struck a blow is
    /// a ghost (FAIL). Pictures of the second battle's start are saved for the lead to judge; pass
    /// <c>--trace-numbers</c> for the numbers' trace.
    /// </summary>
    internal sealed class NumberGhostSelfTest : MonoBehaviour
    {
        private const int F2Supercharge = 0x3c, F4AutoBattle = 0x3e, ConfirmKey = 0x1c;
        private const string ModId = "boss-bars";
        private readonly List<string> _numbersB = new List<string>();
        private string _shots;
        private bool _started, _finish, _reload;
        private double _readySince = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-number-ghost") is not { Length: > 0 }) return;
            var test = new GameObject("Number ghost check").AddComponent<NumberGhostSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._reload = GameSettings.HasFlag(Environment.GetCommandLineArgs(), "number-ghost-reload");
            string shots = GameSettings.Arg("number-ghost-shots");
            test._shots = string.IsNullOrEmpty(shots)
                ? Path.Combine(Paths.Data, "number-ghost-shots")
                : Path.IsPathRooted(shots) ? shots : Path.Combine(Paths.Data, shots);
        }

        private static (int F, int G, int N) Parse(string part)
        {
            var p = part.Split(',');
            if (p.Length != 3 || !int.TryParse(p[0], out int f) || !int.TryParse(p[1], out int g) || !int.TryParse(p[2], out int n))
                throw new FormatException("--selftest-number-ghost wants F,G,N;F,G,N");
            return (f, g, n);
        }

        private void Update()
        {
            if (_started || _finish || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private IEnumerator<WaitForEndOfFrame> Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            string file = Path.Combine(_shots, name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            Debug.Log($"ffx selftest number-ghost: picture {name}: {file}");
        }

        /// <summary>The field holds control for a second (no map change, no message, no menu).</summary>
        private bool FieldHeld(GameHost host, double now)
        {
            var s = host.View.Current;
            if (s != null && s.World.Map != 0 && !s.World.MapChange && !s.World.Battle && s.World.PlayerControl
                && !s.Menus.EscMenu && s.Messages.Count == 0)
            {
                if (_readySince < 0) _readySince = now;
                return now - _readySince > 1.0;
            }
            _readySince = -1;
            return false;
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 300);
            (int F, int G, int N)[] battles;
            try
            {
                var parts = (GameSettings.Arg("selftest-number-ghost") ?? "").Split(';');
                battles = new[] { Parse(parts[0]), Parse(parts.Length > 1 ? parts[1] : parts[0]) };
            }
            catch (FormatException e) { Finish(false, e.Message); yield break; }
            Directory.CreateDirectory(_shots);

            ModRuntime mods = null;
            for (double wait = Time.realtimeSinceStartupAsDouble; mods == null || !mods.On || mods.Host.Find(ModId) == null;)
            {
                if (Time.realtimeSinceStartupAsDouble - wait > 15) { Finish(false, "the mods never loaded (pass --mods)"); yield break; }
                yield return null;
                mods = ModRuntime.Instance;
            }

            int min = GameSettings.Int("number-ghost-min", 100);
            string hit = "none", floatB = null, ghostB = null, numbersB = "none", carriedB = null;
            bool sawHit = false;
            for (int k = 0; k < battles.Length; k++)
            {
                var (f, g, n) = battles[k];
                _readySince = -1;
                double waitFrom = Time.realtimeSinceStartupAsDouble, nextTap = 0;
                while (!FieldHeld(host, Time.realtimeSinceStartupAsDouble))
                {
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (now - waitFrom > 120 || now > deadline) { Finish(false, $"battle {k + 1}: the field never gave control"); yield break; }
                    // the second battle runs at x1 with no party action: AutoBattle and Supercharge off before it starts
                    if (k == 1 && now >= nextTap && host.View.Current is { } fs0 && (fs0.Boosters.AutoBattle || fs0.Boosters.Powerup))
                    { nextTap = now + 0.45; host.Tap(fs0.Boosters.Powerup ? F2Supercharge : F4AutoBattle); }
                    yield return null;
                }
                // --number-ghost-reload: the run's developer save loads again between the battles, as a load would
                int dev = GameSettings.Int("devsave", 0);
                if (k == 1 && _reload && dev > 0)
                {
                    var before = host.View.Current;
                    string from = before != null ? before.World.Level : null;
                    if (!host.Game.RequestDevSave(dev)) { Finish(false, $"cannot ask for developer save {dev}"); yield break; }
                    Debug.Log($"ffx selftest number-ghost: developer save {dev} asked for between the battles (level {from})");
                    bool gone = false;
                    for (double askedAt = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble < deadline;)
                    {
                        double now = Time.realtimeSinceStartupAsDouble;
                        var ls = host.View.Current;
                        if (!gone)
                        {
                            if (ls != null && (ls.World.Level != from || !ls.World.PlayerControl)) gone = true;
                            else if (now - askedAt > 20) { Finish(false, $"developer save {dev} never began to load"); yield break; }
                        }
                        else if (FieldHeld(host, now)) break;
                        yield return null;
                    }
                }
                if (k == 0 && GameSettings.Arg("party") is { Length: 16 } partyHex)
                {
                    var bytes = new byte[8];
                    for (int i = 0; i < 8; i++) bytes[i] = Convert.ToByte(partyHex.Substring(2 * i, 2), 16);
                    Debug.Log($"ffx selftest number-ghost: battle party {partyHex}: {(host.Game.SetBattleParty(bytes) ? "written" : "not written")}");
                }
                if (!host.Game.RequestBattle(f, g, n))
                { Finish(false, $"battle {k + 1}: RequestBattle({f},{g},{n}) refused: {host.Game.LastError}"); yield break; }
                Debug.Log($"ffx selftest number-ghost: battle {k + 1} ({f},{g},{n}) asked at update {(host.View.Current?.Update ?? 0)}");

                long firstUpdate = -1;
                double since = -1, hitAt = -1, winAt = -1, menuAt = -1;
                bool sawBig = false, shotHit = false, shot0 = false, shot1 = false, shot2 = false, shotFloat = false;
                while (Time.realtimeSinceStartupAsDouble < deadline)
                {
                    var s = host.View.Current;
                    if (s == null) { yield return null; continue; }
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (!s.World.Battle)
                    {
                        // the first battle is left by its forced win, the second by this check
                        if (since >= 0) break;
                        yield return null;
                        continue;
                    }
                    if (firstUpdate < 0)
                    {
                        firstUpdate = s.Update; since = now;
                        Debug.Log($"ffx selftest number-ghost: battle {k + 1} ({f},{g},{n}) first in-battle update {firstUpdate}");
                    }
                    double t = now - since;
                    long bu = s.Update - firstUpdate;

                    foreach (var num in s.Effects.Numbers)
                    {
                        if (num.Age >= num.Life) continue;
                        if (k == 0 && !sawBig && num.Digits > 0 && num.Value >= min && num.Age <= 2 && num.Battler >= 20)
                        {
                            sawBig = true; hitAt = now;
                            hit = $"battler {num.Battler} value {num.Value} age {num.Age} life {num.Life} at update {s.Update} (bu {bu})";
                            Debug.Log($"ffx selftest number-ghost: the hit: {hit}");
                        }
                        if (k == 1 && bu <= 2 && num.Age > 2 && carriedB == null)
                        {
                            carriedB = $"battler {num.Battler} value {num.Value} age {num.Age} life {num.Life} at bu {bu}";
                            Debug.Log($"ffx selftest number-ghost: a number of the last battle listed in the second: {carriedB}");
                        }
                        if (k == 1 && _numbersB.Count < 12)
                        {
                            string line = $"b={num.Battler} v={num.Value} age={num.Age} bu={bu}";
                            if (!_numbersB.Contains(line)) _numbersB.Add(line);
                        }
                    }
                    if (k == 1 && _numbersB.Count > 0) numbersB = string.Join(" ", _numbersB);

                    if (k == 0 && s.Menus.BattleWindow != 0 && !sawBig && now >= nextTap)
                    {
                        nextTap = now + 0.45;
                        if (!s.Boosters.Powerup) host.Tap(F2Supercharge);
                        else if (!s.Boosters.AutoBattle) host.Tap(F4AutoBattle);
                        else SelfTestInput.TapIfIdle(host, ConfirmKey, 2);
                    }
                    // at once, while the number is young: a battle ended by its script or a flee leaves it on screen
                    if (k == 0 && sawBig && winAt < 0)
                    {
                        bool won = SelfTestInput.RequestBattleWinForSelfTest(host, Environment.GetCommandLineArgs());
                        Debug.Log($"ffx selftest number-ghost: forced win {(won ? "requested" : "refused: " + host.Game.LastError)} at update {s.Update}");
                        if (won) winAt = now; else hitAt = now - 0.1;   // refused: ask again shortly
                    }
                    if (k == 0 && sawBig && !shotHit) { shotHit = true; yield return Shot("a-hit"); }

                    if (k == 1)
                    {
                        // a ghost shows in the battle's first updates, before anyone has struck a blow (x1: 60 updates = 2 s);
                        // later numbers and floats are the enemy's own blows, as the first run of this check read them
                        bool early = bu < 60;
                        var hud = Ui.Instance != null ? Ui.Instance.BattleHud : null;
                        if (early && ghostB == null && hud != null && hud.VisibleNumbers > 0
                            && hud.PopInfo(0, out int gb, out string gtext, out _, out _, out _, out _))
                        {
                            ghostB = $"{gtext} over battler {gb} at update {s.Update} (bu {bu})";
                            Debug.Log($"ffx selftest number-ghost: the game's own number drawn in the second battle: {ghostB}");
                        }
                        if (early && floatB == null && mods.HudView.TryFindLiveFloat(ModId, mods.HudView.AnimNow, out var sample))
                        {
                            floatB = $"{sample.Kind} {sample.Value} at update {s.Update} (bu {bu})";
                            Debug.Log($"ffx selftest number-ghost: a float in the second battle: {floatB}");
                        }
                        if ((floatB != null || ghostB != null) && !shotFloat) { shotFloat = true; yield return Shot("b-float"); }
                        if (!shot0 && t >= 0.7) { shot0 = true; yield return Shot("b-start"); }
                        if (!shot1 && t >= 2.0) { shot1 = true; yield return Shot("b-mid"); }
                        if (s.Menus.BattleWindow != 0 && menuAt < 0) menuAt = now;
                        if (menuAt >= 0 && !shot2 && now - menuAt >= 0.5) { shot2 = true; yield return Shot("b-menu"); }
                        if (t >= 10 || (menuAt >= 0 && now - menuAt >= 3)) break;
                    }
                    yield return null;
                }
                if (k == 0 && !sawBig)
                { Finish(false, $"the first battle ended with no hit of {min} or more on an enemy (Supercharge on? --mods given?)"); yield break; }
                if (k == 0) sawHit = sawBig;
            }

            bool pass = sawHit && floatB == null && ghostB == null;
            Debug.Log($"ffx selftest number-ghost: hit: {hit}; carried into the second battle: {carriedB ?? "none"}; second battle's numbers: {numbersB}; the game's own drawn: {ghostB ?? "none"}; floats: {floatB ?? "none"}; pictures: {_shots}");
            Finish(pass, pass ? $"no number and no float before a blow in the second battle (carried into it: {carriedB ?? "none"})"
                : ghostB != null ? $"a number of the last battle drawn in the second: {ghostB}"
                : floatB != null ? $"a float with no blow behind it in the second battle: {floatB}"
                : "no hit in the first battle");
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-number-ghost: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.5f);
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
