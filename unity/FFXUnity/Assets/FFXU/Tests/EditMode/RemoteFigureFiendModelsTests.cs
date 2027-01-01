// FFXU (lane mp-fiends-host): the fiend models that are loaded (FiendModels): a mod can ask for every monster of the game, so
// few are read at once, few are kept, none that a figure shows is given back, and one given back leaves nothing behind.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Runtime;
using FFXU.Runtime.Field;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public sealed class RemoteFigureFiendModelsTests
{
    private const int Monsters = 341;

    /// <summary>The game's files, as slow as a test wants them: it counts what is read and what is alive by itself.</summary>
    private sealed class Files : FiendModels.ISource
    {
        public readonly List<string> Asked = new List<string>(), Unloaded = new List<string>();
        public readonly HashSet<string> Missing = new HashSet<string>(), Alive = new HashSet<string>();
        private readonly List<(string Model, TaskCompletionSource<ClassicLibrary.Asset?> Done)> _reading = new List<(string, TaskCompletionSource<ClassicLibrary.Asset?>)>();
        private readonly Dictionary<string, int> _looks = new Dictionary<string, int>();
        public int MostReading, MostAlive;
        public int Reading => _looks.Count;

        public bool Failed(string model) => Missing.Contains(model) && Asked.Contains(model);

        public Task<ClassicLibrary.Asset?>? Load(string model)
        {
            if (!_looks.TryGetValue(model, out int looks))
            {
                Asked.Add(model);
                if (Missing.Contains(model)) return null;
            }
            _looks[model] = looks + 1;
            MostReading = Math.Max(MostReading, Reading);
            if (looks == 0) return null; // its file is made first
            var done = new TaskCompletionSource<ClassicLibrary.Asset?>();
            _reading.Add((model, done));
            return done.Task;
        }

        public void Unload(string model, ClassicLibrary.Asset asset)
        {
            Assert.That(Alive.Remove(model), Is.True, model + " is given back once");
            Unloaded.Add(model);
            asset.Dispose();
        }

        /// <summary>The model read longest is there now.</summary>
        public void Finish(bool readable = true)
        {
            if (_reading.Count == 0) return;
            var (model, done) = _reading[0];
            _reading.RemoveAt(0);
            _looks.Remove(model);
            if (readable) Alive.Add(model);
            MostAlive = Math.Max(MostAlive, Alive.Count);
            done.SetResult(readable ? new ClassicLibrary.Asset(new GltfExtras(), "chr", model) : null);
        }
    }

    private static string M(int id) => RemoteFigures.FiendModel(id);

    [Test]
    public void AModThatGoesThroughEveryFiendReadsFewAtATimeAndKeepsFew()
    {
        var files = new Files();
        var models = new FiendModels(files);
        FiendModels.Model? shown = null;
        for (int round = 0, frame = 0; round < 2; round++)
            for (int id = 1; id <= Monsters; id++, frame++)
            {
                shown?.Release();
                shown = models.Take(M(id));
                models.Step();
                if (frame % 3 == 0) files.Finish();
                Assert.That(files.Reading, Is.LessThanOrEqualTo(FiendModels.MostImports), "frame " + frame);
                Assert.That(files.Alive.Count, Is.LessThanOrEqualTo(FiendModels.MostKept), "frame " + frame);
            }
        for (int i = 0; i < 20 && shown!.Asset == null; i++) { models.Step(); files.Finish(); }
        models.Step();
        Assert.That(shown!.Asset, Is.Not.Null, "the one it stops at comes");
        Assert.That(files.Alive, Does.Contain(shown.Name));
        Assert.That((FiendModels.MostImports, FiendModels.MostKept), Is.EqualTo((4, 32)));
        Assert.That((files.MostReading, files.MostAlive), Is.EqualTo((4, 32)), "the room there is gets used");
    }

    [Test]
    public void WhatNobodyWantsAnyMoreIsNotRead()
    {
        var files = new Files();
        var models = new FiendModels(files);
        var held = Enumerable.Range(1, 4).Select(id => models.Take(M(id))).ToArray();
        models.Step();
        for (int id = 100; id < 200; id++)
        {
            var passing = models.Take(M(id));
            models.Step();
            Assert.That(passing.Waiting, Is.True, "four are being read");
            passing.Release();
        }
        var last = models.Take(M(300));
        for (int i = 0; i < 20; i++) { models.Step(); files.Finish(); }
        models.Step();
        Assert.That(files.Asked, Is.EqualTo(new[] { "m001", "m002", "m003", "m004", "m300" }));
        foreach (var m in held) Assert.That(m.Asset, Is.Not.Null);
        Assert.That(last.Asset, Is.Not.Null);
    }

    [Test]
    public void FiguresOfOneKindShareItsModel()
    {
        var files = new Files();
        var models = new FiendModels(files);
        var pack = Enumerable.Range(0, 16).Select(_ => models.Take(M(9))).ToArray();
        for (int i = 0; i < 4; i++) { models.Step(); files.Finish(); }
        models.Step();
        Assert.That(files.Asked, Is.EqualTo(new[] { "m009" }));
        foreach (var m in pack) Assert.That(m.Asset, Is.SameAs(pack[0].Asset).And.Not.Null);
        Assert.That(pack[3].SeatFor(null), Is.SameAs(pack[8].SeatFor(null)), "and its measure");
    }

    [Test]
    public void AModelAFigureShowsIsNeverGivenBack()
    {
        var files = new Files();
        var models = new FiendModels(files);
        var shown = Enumerable.Range(1, RemoteFigures.MaxFiends - 1).Select(id => models.Take(M(id))).ToArray();
        for (int i = 0; i < 100; i++) { models.Step(); files.Finish(); }
        models.Step();
        var assets = shown.Select(m => m.Asset).ToArray();
        Assert.That(assets, Has.None.Null);
        for (int id = 100; id < 300; id++) // the last figure goes through two hundred others
        {
            var one = models.Take(M(id));
            for (int i = 0; i < 4; i++) { models.Step(); files.Finish(); }
            models.Step();
            Assert.That(one.Asset, Is.Not.Null, one.Name);
            one.Release();
            Assert.That(files.Alive.Count, Is.LessThanOrEqualTo(FiendModels.MostKept));
        }
        Assert.That(files.Unloaded.Count, Is.EqualTo(223 - 32));
        Assert.That(files.Unloaded, Is.EqualTo(Enumerable.Range(100, 191).Select(M)), "the one not used for longest goes first");
        for (int i = 0; i < shown.Length; i++) Assert.That(shown[i].Asset, Is.SameAs(assets[i]).And.Not.Null, shown[i].Name);

        // one that is shown again counts as used
        models.Take(M(291)).Release();
        models.Take(M(999));
        for (int i = 0; i < 4; i++) { models.Step(); files.Finish(); }
        Assert.That(files.Unloaded[^1], Is.EqualTo("m292"));
    }

    [Test]
    public void EveryFigureGetsItsNextModelWhileItStillShowsTheLast()
    {
        var files = new Files();
        var models = new FiendModels(files);
        var drawn = Enumerable.Range(1, RemoteFigures.MaxFiends).Select(id => models.Take(M(id))).ToArray();
        for (int i = 0; i < 100; i++) { models.Step(); files.Finish(); }
        models.Step();
        // all 24 change at once: 48 models are wanted, and only 32 have room
        var next = Enumerable.Range(101, RemoteFigures.MaxFiends).Select(id => models.Take(M(id))).ToArray();
        for (int frame = 0; frame < 200; frame++)
        {
            models.Step();
            files.Finish();
            Assert.That(files.Alive.Count + files.Reading, Is.LessThanOrEqualTo(FiendModels.MostKept));
            for (int i = 0; i < next.Length; i++)
            {
                if (next[i].Asset == null) { Assert.That(files.Unloaded, Does.Not.Contain(drawn[i].Name), "still shown"); continue; }
                if (drawn[i] != next[i]) { drawn[i].Release(); drawn[i] = next[i]; }
            }
        }
        foreach (var m in next) Assert.That(m.Asset, Is.Not.Null, m.Name);
    }

    [Test]
    public void AModelThatIsNotThereTakesNoRoom()
    {
        var files = new Files();
        var models = new FiendModels(files);
        for (int id = 901; id <= 960; id++) files.Missing.Add(M(id));
        var none = Enumerable.Range(901, 60).Select(id => models.Take(M(id))).ToArray();
        var one = models.Take(M(9));
        for (int i = 0; i < 60; i++) { models.Step(); files.Finish(); }
        models.Step();
        foreach (var m in none) Assert.That((m.Failed, m.Asset), Is.EqualTo((true, (ClassicLibrary.Asset?)null)), m.Name);
        Assert.That(one.Asset, Is.Not.Null);
        Assert.That(models.Kept, Is.EqualTo(1));
        foreach (var m in none) m.Release();

        var bad = models.Take(M(10)); // its file does not read
        for (int i = 0; i < 3; i++) { models.Step(); files.Finish(readable: false); }
        models.Step();
        Assert.That(bad.Failed, Is.True);
        bad.Release();
        Assert.That(models.Kept, Is.EqualTo(1));
    }

    [Test]
    public void WhenTheFiguresAreGoneSoAreTheirModels()
    {
        var files = new Files();
        var models = new FiendModels(files);
        var held = Enumerable.Range(1, 6).Select(id => models.Take(M(id))).ToArray();
        for (int i = 0; i < 20; i++) { models.Step(); files.Finish(); }
        models.Step();
        for (int i = 0; i < 5; i++) held[i].Release();
        Assert.That(files.Unloaded, Is.Empty, "a figure may come back");
        models.Forget();
        Assert.That(files.Unloaded, Is.EquivalentTo(new[] { "m001", "m002", "m003", "m004", "m005" }));
        var late = models.Take(M(7));
        models.Step(); models.Step();
        models.Dispose();
        Assert.That(files.Alive, Is.EquivalentTo(new[] { "m006" }), "still shown");
        held[5].Release();
        files.Finish();
        late.Release();
        Assert.That(files.Alive, Is.Empty, "one that comes in after the end is given back too");

        models = new FiendModels(files);
        var going = models.Take(M(8));
        models.Step(); models.Step();
        going.Release();
        models.Forget();
        Assert.That(models.Importing, Is.EqualTo(1), "its thread runs on: it counts until it is there");
        files.Finish();
        models.Step();
        models.Forget();
        Assert.That((models.Importing, files.Unloaded[^1]), Is.EqualTo((0, "m008")));
        Assert.That(files.Alive, Is.Empty);
    }

    [Test]
    public void MakingAndRemovingAFiendInTurnReadsNoMoreAtATime()
    {
        var files = new Files();
        var models = new FiendModels(files);
        for (int id = 1; id <= Monsters; id++)
        {
            var one = models.Take(M(id));
            models.Step();
            one.Release();
            models.Step(); // a frame without any figure
            models.Forget();
            if (id % 5 == 0) files.Finish();
            Assert.That(files.Reading, Is.LessThanOrEqualTo(FiendModels.MostImports), "fiend " + id);
        }
    }

    // ---- with files that Unity reads ------------------------------------------------------------------------------------

    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>A library that has these files imported already.</summary>
    private static ClassicLibrary Library(params (string Model, string Path)[] files)
    {
        var library = (ClassicLibrary)FormatterServices.GetUninitializedObject(typeof(ClassicLibrary));
        void Set(string field, object value) => typeof(ClassicLibrary).GetField(field, Fields)!.SetValue(library, value);
        var paths = new Dictionary<(string, string), string>();
        foreach (var f in files) paths[("chr", f.Model)] = f.Path;
        Set("_paths", paths);
        Set("_assets", new Dictionary<(string, string), Task<ClassicLibrary.Asset?>>());
        foreach (string set in new[] { "_pending", "_errors", "_quiet" }) Set(set, new HashSet<(string, string)>());
        Set("_cancel", new CancellationTokenSource());
        Set("<Log>k__BackingField", new FFXU.Runtime.Setup.LoadLog());
        return library;
    }

    /// <summary>A model of one triangle with a picture of 6 x 10.</summary>
    private static void WriteModel(string path)
    {
        var picture = new Texture2D(6, 10, TextureFormat.RGBA32, false);
        byte[] png = picture.EncodeToPNG();
        Object.DestroyImmediate(picture);
        var bin = new MemoryStream();
        var w = new BinaryWriter(bin);
        foreach (float f in new[] { 0f, 0f, 0f, 1f, 0f, 0f, 0f, -5f, 0f }) w.Write(f);
        foreach (float f in new[] { 0f, 0f, 1f, 0f, 0f, 1f }) w.Write(f);
        foreach (ushort i in new ushort[] { 0, 1, 2, 0 }) w.Write(i);
        int at = (int)bin.Length;
        w.Write(png);
        while (bin.Length % 4 != 0) w.Write((byte)0);
        string json = "{\"asset\":{\"version\":\"2.0\"},\"scene\":0,\"scenes\":[{\"nodes\":[0]}],\"nodes\":[{\"mesh\":0,\"name\":\"part\"}],"
            + "\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0,\"TEXCOORD_0\":1},\"indices\":2,\"material\":0}]}],"
            + "\"materials\":[{\"pbrMetallicRoughness\":{\"baseColorTexture\":{\"index\":0}}}],\"textures\":[{\"source\":0}],"
            + "\"images\":[{\"bufferView\":3,\"mimeType\":\"image/png\"}],\"buffers\":[{\"byteLength\":" + bin.Length + "}],"
            + "\"bufferViews\":[{\"buffer\":0,\"byteOffset\":0,\"byteLength\":36},{\"buffer\":0,\"byteOffset\":36,\"byteLength\":24},"
            + "{\"buffer\":0,\"byteOffset\":60,\"byteLength\":6},{\"buffer\":0,\"byteOffset\":" + at + ",\"byteLength\":" + png.Length + "}],"
            + "\"accessors\":[{\"bufferView\":0,\"componentType\":5126,\"count\":3,\"type\":\"VEC3\",\"min\":[0,-5,0],\"max\":[1,0,0]},"
            + "{\"bufferView\":1,\"componentType\":5126,\"count\":3,\"type\":\"VEC2\"},{\"bufferView\":2,\"componentType\":5123,\"count\":3,\"type\":\"SCALAR\"}]}";
        while (json.Length % 4 != 0) json += " ";
        using var file = new BinaryWriter(File.Create(path));
        file.Write(0x46546C67u); file.Write(2u); file.Write((uint)(28 + json.Length + bin.Length));
        file.Write((uint)json.Length); file.Write(0x4E4F534Au); file.Write(Encoding.ASCII.GetBytes(json));
        file.Write((uint)bin.Length); file.Write(0x004E4942u); file.Write(bin.ToArray());
    }

    private static IEnumerator Until(Func<bool> done, Action? step = null)
    {
        var limit = DateTime.UtcNow.AddSeconds(60);
        while (!done())
        {
            Assert.That(DateTime.UtcNow, Is.LessThan(limit), "it never comes");
            step?.Invoke();
            yield return null;
        }
    }

    /// <summary>What a shown model is made of: its mesh, its material and its picture.</summary>
    private static Object[] Made(ClassicLibrary.Instance model)
    {
        var r = model.Parts[0].Renderer;
        var material = r.sharedMaterials[0];
        var picture = material.GetTexturePropertyNames().Select(material.GetTexture).First(t => t != null && t.width == 6 && t.height == 10);
        return new Object[] { model.Parts[0].Mesh, material, picture };
    }

    [UnityTest]
    public IEnumerator AModelGivenBackLeavesNothingBehindAndTheGamesOwnCopyIsLeftAlone()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ffxu-fiends-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var stage = new GameObject("stage");
        FiendModels? models = null;
        try
        {
            var files = Enumerable.Range(1, FiendModels.MostKept + 1).Select(id => (M(id), Path.Combine(folder, M(id) + ".glb"))).ToArray();
            foreach (var (_, path) in files) WriteModel(path);
            var library = Library(files);
            // a battle shows m001 from the library
            var fought = library.Load("chr", "m001")!;
            yield return Until(() => fought.IsCompleted);
            var fight = fought.Result!.Instantiate(stage.transform, CancellationToken.None);
            yield return Until(() => fight.IsCompleted);
            var battle = Made(fight.Result!);

            var cache = models = new FiendModels(new FiendModels.OfLibrary(library));
            var first = models.Take("m001");
            yield return Until(() => first.Asset != null, models.Step);
            var make = first.Asset!.Instantiate(stage.transform, CancellationToken.None);
            yield return Until(() => make.IsCompleted);
            var mine = Made(make.Result!);
            foreach (var o in mine) Assert.That(o != null, Is.True);
            for (int i = 0; i < mine.Length; i++) Assert.That(mine[i], Is.Not.SameAs(battle[i]), "a copy of its own");

            // the rest of what it keeps, read side by side as figures that come at once have them, and let go in order
            var shown = Enumerable.Range(2, FiendModels.MostKept - 1).Select(id => cache.Take(M(id))).ToList();
            yield return Until(() => shown.All(m => m.Asset != null), cache.Step);
            foreach (var m in shown) m.Release();
            Assert.That(models.Kept, Is.EqualTo(FiendModels.MostKept));
            var last = models.Take(M(FiendModels.MostKept + 1)); // m001 is still shown: m002 has to go
            yield return Until(() => last.Asset != null, cache.Step);
            Assert.That(shown[0].Asset == null && shown[1].Asset != null, Is.True, "m002 and no other");
            last.Release();
            foreach (var o in mine) Assert.That(o != null, Is.True, "in use");
            Assert.That(models.Kept, Is.EqualTo(FiendModels.MostKept));

            Object.DestroyImmediate(make.Result!.Root);
            first.Release();
            models.Forget();
            Assert.That(models.Kept, Is.Zero);
            foreach (var o in mine) Assert.That(o == null, Is.True, "destroyed");
            foreach (var o in battle) Assert.That(o != null, Is.True, "the battle's is not the figures' to destroy");
            Assert.That(library.Held("chr", "m001"), Is.SameAs(fought.Result));
            fought.Result.Dispose();
        }
        finally
        {
            models?.Dispose();
            Object.DestroyImmediate(stage);
            Directory.Delete(folder, true);
            GameStateView.ClearModelBoundsForTest();
        }
    }
}
