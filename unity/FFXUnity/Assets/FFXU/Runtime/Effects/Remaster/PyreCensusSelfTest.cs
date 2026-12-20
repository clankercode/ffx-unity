// FFXU (lane B581, endgame-pyreflies): the big bodies' census: each monster's sampled size and the pyreflies it releases.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime.Effects.Remaster
{
    /// <summary>
    /// Lane B581: <c>--selftest-pyre-census=OUT_TSV --pyre-census-battles=SAVE:F,G,N;SAVE:F,G,N;...</c>. For each entry it
    /// loads the developer save, starts the battle, lets every monster's model come in, then samples each monster's body
    /// as PyreSmoke does at its death (<see cref="BodySampler"/>: the bulk radius) and writes the body, the count
    /// <see cref="PyreSmoke.CountForRadius"/> gives it and the count before lane B581 (the 64 cap) to the TSV. No fiend is
    /// harmed: the census only reads the posed bodies, so a boss that ends in a cutscene is measured too.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class PyreCensusSelfTest : MonoBehaviour
    {
        private readonly List<(int Save, int F, int G, int N)> _entries = new();
        private string _out = "";
        private double _deadline;
        private bool _done;
        private readonly BodySampler _sampler = new();
        private readonly Vector3[] _points = new Vector3[PyreSmoke.Points];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            string? path = GameSettings.Arg("selftest-pyre-census");
            if (string.IsNullOrEmpty(path)) return;
            var go = new GameObject("Pyre census self-test");
            DontDestroyOnLoad(go);
            var t = go.AddComponent<PyreCensusSelfTest>();
            t._out = path!;
            t.Parse(GameSettings.Arg("pyre-census-battles") ?? "");
        }

        /// <summary>
        /// Parses <c>SAVE:F,G,N</c> entries split by <c>;</c> or <c>+</c> (a hidden test-box run passes its arguments through
        /// tmc, which keeps only the text before the first <c>;</c>); bad entries are skipped.
        /// </summary>
        private static readonly char[] EntrySeparators = { ';', '+' };

        internal static List<(int Save, int F, int G, int N)> ParseEntries(string arg)
        {
            var list = new List<(int, int, int, int)>();
            foreach (var tok in arg.Split(EntrySeparators))
            {
                var p = tok.Trim().Split(':');
                if (p.Length != 2 || !int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int s) || s <= 0) continue;
                var b = p[1].Split(',');
                if (b.Length == 3 && int.TryParse(b[0], out int f) && int.TryParse(b[1], out int g) && int.TryParse(b[2], out int n))
                    list.Add((s, f, g, n));
            }
            return list;
        }

        private void Parse(string arg) => _entries.AddRange(ParseEntries(arg));

        /// <summary>The count before lane B581: the same line, capped at 64.</summary>
        internal static int CountBefore(float radius) => Math.Min(PyreSmoke.CountForRadius(radius), 64);

        private void Start()
        {
            _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 600);
            StartCoroutine(Run());
        }

        private bool Late() => Time.realtimeSinceStartupAsDouble >= _deadline;

        private IEnumerator Run()
        {
            while (!Late() && (GameHost.Instance == null || !GameHost.Instance.Started || GameHost.Instance.Game == null || StateView3D.Instance == null))
                yield return null;
            if (Late()) { Finish(false, "timed out waiting for boot"); yield break; }
            var host = GameHost.Instance!;
            var world = StateView3D.Instance!;
            while (!Late() && (host.View.Current == null || host.View.Current.Update < 35)) yield return null;
            var tsv = new StringBuilder(4096);
            tsv.AppendLine("battle\tslot\tmodel\tpoints\tbulk_radius\taabb_radius\tflies_before\tflies_after");
            int measured = 0, failed = 0;
            foreach (var e in _entries)
            {
                if (Late()) break;
                string label = FormattableString.Invariant($"{e.Save}:{e.F},{e.G},{e.N}");
                string? err = null;
                yield return LoadSave(host, e.Save, m => err = m);
                if (err == null) yield return StartBattle(host, e.F, e.G, e.N, m => err = m);
                if (err != null) { tsv.AppendLine($"{label}\t-\t-\t0\t0\t0\t0\t0\t{err}"); failed++; continue; }
                // the monsters come in with the battle's opening: let their poses settle
                double settle = Time.realtimeSinceStartupAsDouble + 4.0;
                while (!Late() && Time.realtimeSinceStartupAsDouble < settle) yield return null;
                var s = host.View.Current;
                if (s == null) { failed++; continue; }
                foreach (var a in s.Actors)
                {
                    if (a.Kind != 1) continue;
                    var rig = world.RigView((ushort)a.Slot);
                    var model = world.ActorModel((ushort)a.Slot);
                    uint seed = (uint)a.Slot * 2654435761u + 7u;
                    int n = rig != null ? _sampler.Sample(rig, _points, seed, model) : model != null ? _sampler.Sample(model, _points, seed) : 0;
                    float bulk = n > 0 ? Mathf.Max(_sampler.BulkRadius, 1f) : 0f;
                    int before = n > 0 ? CountBefore(bulk) : PyreSmoke.CountForRadius(PyreSmoke.FallbackRadius);
                    int after = n > 0 ? PyreSmoke.CountForRadius(bulk) : before;
                    tsv.AppendLine(FormattableString.Invariant($"{label}\t{a.Slot}\t{a.Model}\t{n}\t{bulk:F1}\t{_sampler.Radius:F1}\t{before}\t{after}"));
                    Debug.Log(FormattableString.Invariant($"ffx pyre-census: {label} slot {a.Slot} model {a.Model} points {n} bulk radius {bulk:F1} flies {before} -> {after}"));
                    measured++;
                }
            }
            string path = Path.IsPathRooted(_out) ? _out : Path.Combine(Directory.GetCurrentDirectory(), _out);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, tsv.ToString());
            Finish(measured > 0, $"{measured} bodies measured, {failed} battle(s) not reached, written to {path}");
        }

        private IEnumerator LoadSave(GameHost host, int save, Action<string?> done)
        {
            var game = host.Game!;
            string? before = host.View.Current?.World.Level;
            if (!game.RequestDevSave(save)) { done($"devsave_refused:{game.LastError}"); yield break; }
            double start = Time.realtimeSinceStartupAsDouble, end = start + 20;
            while (!Late() && Time.realtimeSinceStartupAsDouble < end)
            {
                var s = host.View.Current;
                var w = StateView3D.Instance;
                if (s != null && !s.World.MapChange && !s.World.SceneLoading && w != null && !w.LoadHolding && w.MapLevel == s.World.Level
                    && w.ModelsPending == 0 && Time.realtimeSinceStartupAsDouble - start > (s.World.Level != before ? 1.5 : 4.0))
                { done(null); yield break; }
                yield return null;
            }
            done($"devsave_timeout_from_{before}");
        }

        private IEnumerator StartBattle(GameHost host, int field, int group, int formation, Action<string?> done)
        {
            var game = host.Game!;
            double req = Time.realtimeSinceStartupAsDouble + 8;
            bool ok = false;
            while (!Late() && Time.realtimeSinceStartupAsDouble < req)
            {
                if (game.RequestBattle(field, group, formation)) { ok = true; break; }
                double wait = Time.realtimeSinceStartupAsDouble + 0.25;
                while (Time.realtimeSinceStartupAsDouble < wait) yield return null;
            }
            if (!ok) { done($"battle_refused:{game.LastError}"); yield break; }
            double end = Time.realtimeSinceStartupAsDouble + 25;
            while (!Late() && Time.realtimeSinceStartupAsDouble < end)
            {
                var s = host.View.Current;
                var w = StateView3D.Instance;
                if (s != null && s.World.Battle && !s.World.MapChange && !s.World.SceneLoading && w != null && !w.LoadHolding
                    && w.MapLevel == s.World.Level && w.ModelsPending == 0)
                { done(null); yield break; }
                yield return null;
            }
            done("battle_timeout");
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest pyre-census: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Quit(pass));
        }

        private static IEnumerator Quit(bool pass)
        {
            yield return null;
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
