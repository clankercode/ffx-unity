// FFXU (lane mp-fiends-host): every monster of the game as a mod's fiend: on the ground over its whole stance, none pulled
// into it, its tag over its head. The models come from the player's own game (never from git): the test runs only when
// FFXU_HD_CENSUS_DIR points at an import cache's chr folder holding mNNN.glb (`ffx-import --out DIR chr m001 ...`) and the
// game is there for the stances.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Field;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public sealed class RemoteFigureFiendCensusTests
{
    /// <summary>The models review 1 names: deep in the ground, already right, and at rest.</summary>
    private static readonly int[] Sunk = { 6, 7, 8, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 44, 45, 115, 123, 130 },
        Right = { 1, 9, 16, 112 }, AtRest = { 248, 249, 250 }, Skinless = { 173, 191, 192, 257, 260, 261 };

    private static readonly List<Vector3> Points = new List<Vector3>();

    /// <summary>The lowest and highest drawn point over <paramref name="foot"/>, by this test's own reading.</summary>
    private static (float Low, float High) Span(ClassicLibrary.Instance model, Mesh bake, float foot)
    {
        float low = float.MaxValue, high = float.MinValue;
        foreach (var part in model.Parts)
        {
            Matrix4x4 at;
            if (part.Renderer is SkinnedMeshRenderer skin)
            {
                skin.BakeMesh(bake, true);
                bake.GetVertices(Points);
                at = Matrix4x4.TRS(skin.transform.position, skin.transform.rotation, Vector3.one);
            }
            else { part.Mesh.GetVertices(Points); at = part.Renderer.transform.localToWorldMatrix; }
            foreach (var p in Points)
            {
                float y = at.MultiplyPoint3x4(p).y - foot;
                if (y < low) low = y;
                if (y > high) high = y;
            }
        }
        return (low, high);
    }

    [UnityTest, Timeout(1200000)]
    public IEnumerator EveryFiendStandsOnTheGroundUnderItsTag()
    {
        string? dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR"), game = Paths.Game;
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir) || string.IsNullOrEmpty(game))
            Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache's chr folder holding mNNN.glb, and FFX_GAME_DIR");
        var files = Directory.GetFiles(dir!, "m???.glb").OrderBy(f => f, StringComparer.Ordinal).ToArray();
        if (files.Length == 0) Assert.Ignore("no monster in FFXU_HD_CENSUS_DIR");
        string cache = Path.Combine(Path.GetTempPath(), "ffxu-fiend-census-" + Guid.NewGuid().ToString("N"));
        using var core = new FfxGame(false);
        Assert.That(core.ClassicOpen(game!, cache), Is.True, "the archive");
        var bake = new Mesh();
        var watch = new System.Diagnostics.Stopwatch();
        var wrong = new List<string>();
        var table = new StringBuilder("model  poses   low before   low now   raised   tag   ms in all   slowest pose\n");
        int stances = 0, before = 0, deep = 0, now = 0, raised = 0, over = 0, skinless = 0;
        double worst = 0;
        var costs = new List<double>();
        try
        {
            foreach (string file in files)
            {
                string model = Path.GetFileNameWithoutExtension(file);
                if (!int.TryParse(model.Substring(1), out int id)) continue;
                var load = ClassicLibrary.LoadForTestAsync(file, "chr", model, CancellationToken.None);
                while (!load.IsCompleted) yield return null;
                using var asset = load.Result!;
                var figure = new GameObject("figure");
                figure.transform.SetPositionAndRotation(new Vector3(12f, 40f, 5f), Quaternion.Euler(0f, 30f, 0f));
                try
                {
                    var make = asset.Instantiate(figure.transform, CancellationToken.None, drapeCloth: true, waitHair: false);
                    while (!make.IsCompleted) yield return null;
                    var made = make.Result!;
                    made.Root.transform.localRotation = Quaternion.Euler(0f, 0f, 180f);
                    var bones = new StateView3D.BoneDriver(made);
                    if (bones.RigidCount > 0) bones.AttachClipBases(FfxGame.ClassicModelBases(model));
                    var stance = FiendStance.Read(game, core, id);
                    var seat = new FiendSeat(stance);
                    int poses = 0;
                    double all = 0, slowest = 0;
                    for (; !seat.Done; poses++)
                    {
                        watch.Restart();
                        seat.Step(made, bones);
                        double ms = watch.Elapsed.TotalMilliseconds;
                        all += ms;
                        slowest = Math.Max(slowest, ms);
                    }
                    costs.Add(all / poses);
                    worst = Math.Max(worst, slowest);

                    float low = float.MaxValue, high = float.MinValue;
                    for (int f = 0; f < (stance?.Frames ?? 1); f++)
                    {
                        if (stance != null) bones.Play(stance, f / stance.Fps);
                        var (l, h) = Span(made, bake, figure.transform.position.y);
                        low = Mathf.Min(low, l);
                        high = Mathf.Max(high, h);
                    }
                    if (stance != null) stances++;
                    if (low < -0.5f) before++;
                    if (low < -3f) deep++;
                    if (low + seat.Raise < -0.5f) { now++; wrong.Add($"{model} is {-(low + seat.Raise):F1} in the ground"); }
                    if (seat.Raise > 0.5f) raised++;
                    if (low > 0.5f) over++;
                    if (made.Parts.All(p => p.Renderer is not SkinnedMeshRenderer)) skinless++;
                    // half a unit of leeway: the seat's poses lie between the whole frames read here too, as the drawn ones do
                    if (seat.Raise > Mathf.Max(0f, -low) + 0.5f) wrong.Add($"{model} floats {low + seat.Raise:F1} over the ground");
                    if (seat.Raise < 0f) wrong.Add($"{model} is pulled down by {-seat.Raise:F1}");
                    if (seat.Height < high + seat.Raise - 2f || seat.Height > Mathf.Max(1f, high + seat.Raise) + 0.5f)
                        wrong.Add($"{model}'s tag hangs at {seat.Height:F1}, its top is {high + seat.Raise:F1}");
                    if (Sunk.Contains(id) && seat.Raise < 3f) wrong.Add($"{model} was in the ground and is raised by {seat.Raise:F1} only");
                    if (Right.Contains(id) && seat.Raise > 0.5f) wrong.Add($"{model} stood right and is raised by {seat.Raise:F1}");
                    if (AtRest.Contains(id) && (stance != null || seat.Raise < 5f)) wrong.Add($"{model} stands at rest, raised by {seat.Raise:F1}");
                    table.Append(FormattableString.Invariant($"{model} {poses,4} {low,10:F2} {low + seat.Raise,10:F2} {seat.Raise,8:F2} {seat.Height,7:F2} {all,8:F1} {slowest,8:F2}\n"));
                }
                finally { Object.DestroyImmediate(figure); }
            }
        }
        finally
        {
            Object.DestroyImmediate(bake);
            GameStateView.ClearModelBoundsForTest();
            if (Directory.Exists(cache)) Directory.Delete(cache, true);
        }
        costs.Sort();
        table.Append(FormattableString.Invariant($"a pose costs {costs[costs.Count / 2]:F2} ms at the median model, {costs[costs.Count * 95 / 100]:F2} at the 95th of 100, {costs[^1]:F2} at the most (editor)\n"));
        table.Append(FormattableString.Invariant($"{files.Length} models, {stances} with a stance, {skinless} without a skin; more than 0.5 in the ground: {before} before ({deep} more than 3), {now} now; raised {raised}, over the ground of themselves {over}; slowest pose {worst:F1} ms\n"));
        TestContext.WriteLine(table.ToString());
        foreach (int id in Sunk.Concat(Right).Concat(AtRest).Concat(Skinless))
            if (!files.Any(f => Path.GetFileNameWithoutExtension(f) == RemoteFigures.FiendModel(id))) TestContext.WriteLine("not in the folder: " + RemoteFigures.FiendModel(id));
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
    }
}
