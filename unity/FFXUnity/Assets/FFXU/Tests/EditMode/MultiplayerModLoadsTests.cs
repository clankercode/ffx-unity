// FFXU (lane opt-tests-mp-editmode): the multiplayer mod for its tests, its Lua compiled once for all of them.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using FFXU.Modding;
using MoonSharp.Interpreter;
using MoonSharp.Interpreter.Debugging;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    /// <summary>
    /// Loads the mod into a host as <see cref="ModHost.LoadAll"/> does, without compiling its 700 KB of Lua again. That took some
    /// 100 ms a host, and the tests make thousands of hosts. Every host still has a sandbox, globals and modules of its own: what
    /// they share is the compiled code, which MoonSharp never writes to. <see cref="MultiplayerModLoadsTests"/> holds the two ways
    /// of loading to each other; the tests of the load itself go by the host's own.
    /// </summary>
    internal static class MultiplayerModLoads
    {
        internal const string Id = "multiplayer";

        private sealed class Chunk { public IList Code; public SourceCode Source; }

        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo ByteCode = Field(typeof(Script), "m_ByteCode", Private), Sources = Field(typeof(Script), "m_Sources", Private);
        private static readonly FieldInfo Code = Field(ByteCode.FieldType, "Code", BindingFlags.Instance | BindingFlags.Public);
        private static readonly MethodInfo Range = Method(Code.FieldType, "GetRange"), Append = Method(Code.FieldType, "AddRange");
        private static readonly MethodInfo Owner = Method(typeof(SourceCode), "set_" + nameof(SourceCode.OwnerScript), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly MethodInfo MakeClosure = Method(typeof(Script), "MakeClosure", Private);
        // (jumps are absolute and lines name their source by its number, so a chunk fits only where it was compiled for)
        private static readonly Dictionary<(string Name, string Source, int At, int Index), Chunk> Compiled = new Dictionary<(string, string, int, int), Chunk>();
        /// <summary>A main.lua shorter than this is a test's own few lines: compiled each time, and not kept.</summary>
        private const int Short = 8192;
        private static (string Name, string Source)[] _libraries;
        private static string _main, _manifest;
        private static readonly List<ModHost> Loaded = new List<ModHost>();

        private static FieldInfo Field(Type type, string name, BindingFlags flags) => type.GetField(name, flags) ?? throw Gone(type, name, "field");
        private static MethodInfo Method(Type type, string name, BindingFlags flags = BindingFlags.Instance | BindingFlags.Public) => type.GetMethod(name, flags) ?? throw Gone(type, name, "method");
        private static Exception Gone(Type type, string name, string kind) =>
            new InvalidOperationException($"MultiplayerModLoads shares compiled Lua through the {kind} {type.FullName}.{name}, which is gone: MoonSharp changed, so change MultiplayerModLoads with it.");

        /// <summary>After each test: its hosts let go of what they hold. A host whose mod put a marker on the map is in the map's
        /// own list until then, and stayed in memory with all of its Lua for the rest of the run. One that throws does not keep the
        /// others: all are let go, then the first error is thrown.</summary>
        internal static void Unload()
        {
            ExceptionDispatchInfo first = null;
            try
            {
                foreach (var host in Loaded)
                {
                    try { host.StoreFolder = null; host.UnloadAll(); }
                    catch (Exception e) { first ??= ExceptionDispatchInfo.Capture(e); }
                }
            }
            finally { Loaded.Clear(); }
            first?.Throw();
        }

        private static string Mod => Path.Combine(Application.streamingAssetsPath, "mods", Id);
        /// <summary>The mod's own main.lua.</summary>
        internal static string Main => _main ??= File.ReadAllText(Path.Combine(Mod, "main.lua"));
        private static string Manifest => _manifest ??= File.ReadAllText(Path.Combine(Mod, ModManifest.FileName));
        private static (string Name, string Source)[] Libraries => _libraries ??= Directory.GetFiles(Path.Combine(Mod, "lib"), "*.lua")
            .OrderBy(file => file, StringComparer.Ordinal).Select(file => ("lib." + Path.GetFileNameWithoutExtension(file), File.ReadAllText(file))).ToArray();

        /// <summary>The mod in <paramref name="host"/>, with <paramref name="main"/> in place of its main.lua and another manifest, when they are given.
        /// Its stand-in folder is not "mods": a test that then loads the real mod over <paramref name="dir"/>/mods would get the stand-in.</summary>
        internal static ModHost.Mod Load(ModHost host, string dir, string main = null, string manifest = null)
        {
            string mods = Path.Combine(dir, "shared-mods"), folder = Path.Combine(mods, Id);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, ModManifest.FileName), manifest ?? Manifest);
            File.WriteAllText(Path.Combine(folder, "main.lua"), "-- (MultiplayerModLoads runs it)");
            Loaded.Add(host);
            host.LoadAll(mods);
            var mod = host.Find(Id);
            Assert.That(mod.Running, Is.True, mod.Error);
            var script = mod.Script;
            var libraries = Libraries.ToDictionary(x => x.Name, x => Shared(script, x.Name.Replace('.', '/') + ".lua", x.Source));
            var require = script.Globals.Get("require");
            script.Globals.Set("require", DynValue.NewCallback((c, a) =>
            {
                // (ModHost.Require, with the chunk at hand)
                string name = a.AsType(0, "require", DataType.String).String;
                if (mod.Required.ContainsKey(name) || !libraries.TryGetValue(name, out var chunk)) return script.Call(require, a.GetArray());
                mod.Required[name] = null;
                DynValue result;
                try { result = script.Call(chunk).ToScalar(); }
                catch { mod.Required.Remove(name); throw; }
                return mod.Required[name] = result.IsNil() ? DynValue.True : result;
            }, "require"));
            main ??= Main;
            mod.Budget.Begin(ModHost.LoadBudgetMs);
            try { script.Call(main.Length < Short ? script.LoadString(main, null, Id + "/main.lua") : Shared(script, "main.lua", main)); }
            catch (InterpreterException e) { Assert.Fail("main.lua: " + (e.DecoratedMessage ?? e.Message)); }
            finally { mod.Budget.End(); }
            return mod;
        }

        /// <summary><see cref="Script.LoadString"/>, which compiles only what was not compiled for this place yet.</summary>
        private static DynValue Shared(Script script, string file, string source)
        {
            var code = (IList)Code.GetValue(ByteCode.GetValue(script));
            var sources = (IList)Sources.GetValue(script);
            int at = code.Count, index = sources.Count;
            if (Compiled.TryGetValue((file, source, at, index), out var chunk))
            {
                Append.Invoke(code, new object[] { chunk.Code });
                sources.Add(chunk.Source);
                return (DynValue)MakeClosure.Invoke(script, new object[] { at, script.Globals });
            }
            var made = script.LoadString(source, null, Id + "/" + file);
            Assert.That(made.Function.EntryPointByteCodeLocation, Is.EqualTo(at), file + " begins where it was put");
            Owner.Invoke(script.GetSourceCode(index), new object[] { null }); // (or what is kept would keep this script, and its host, alive)
            Compiled[(file, source, at, index)] = new Chunk { Code = (IList)Range.Invoke(code, new object[] { at, code.Count - at }), Source = script.GetSourceCode(index) };
            return made;
        }
    }

    /// <summary>The mod that the tests share is the mod that the game loads.</summary>
    public sealed class MultiplayerModLoadsTests
    {
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-loads-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder() { try { MultiplayerModLoads.Unload(); } finally { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } }

        private static ModHost Host() => new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == MultiplayerModLoads.Id, () => 0) { MonotonicMs = () => 1000 };

        private static string Shown(ModHost host) => string.Join("\n", host.Find(MultiplayerModLoads.Id).OpenWindows.SelectMany(w => w.Items.Take(w.Count)).Select(x => x.Kind + " " + x.Text + " " + x.Value));

        /// <summary>Loaded by the host itself, and twice from the shared code: the same work in every frame, the same window, and the same place named for an error.</summary>
        [Test]
        public void TheSharedModDoesWhatTheGamesOwnDoes()
        {
            ModHost real = Host(), first = Host(), second = Host();
            real.LoadAll(Path.Combine(_dir, "none"), MultiplayerCoopTests.Bundled);
            MultiplayerModLoads.Load(first, Path.Combine(_dir, "first"));
            MultiplayerModLoads.Load(second, Path.Combine(_dir, "second"));
            var hosts = new[] { real, first, second };
            foreach (var host in hosts) Assert.That(host.RunAction(MultiplayerModLoads.Id, "window"), Is.Null);
            for (int frame = 0; frame < 40; frame++)
            {
                long[] steps = hosts.Select(host => { host.BeginFrame(); host.PollNet(); return ModFrames.Fire(host, host.Find(MultiplayerModLoads.Id)); }).ToArray();
                Assert.That(steps, Is.All.EqualTo(steps[0]).And.All.GreaterThan(0), "frame " + frame);
            }
            Assert.That(Shown(real), Is.Not.Empty);
            foreach (int i in new[] { 1, 2 }) Assert.That((Shown(hosts[i]), hosts[i].Find(MultiplayerModLoads.Id).Running), Is.EqualTo((Shown(real), true)));
            string[] wrong = hosts.Select(host => host.Find(MultiplayerModLoads.Id).Script.DoString("local ok, why = pcall(require('lib.battle_proto').encode) return tostring(why)").String).ToArray();
            Assert.That(wrong, Is.All.EqualTo(wrong[0]).And.All.Contain("lib/battle_proto.lua:"), "an error names its file and line");
        }

        /// <summary>What one host's mod writes into its modules and globals is its own.</summary>
        [Test]
        public void HostsShareNothingButTheCode()
        {
            ModHost a = Host(), b = Host();
            var one = MultiplayerModLoads.Load(a, Path.Combine(_dir, "a"), "P = require('lib.battle_proto') P.mark = 1 mark = 2").Script;
            var two = MultiplayerModLoads.Load(b, Path.Combine(_dir, "b"), "P = require('lib.battle_proto')").Script;
            Assert.That(one.DoString("return P.mark + mark + (require('lib.battle_proto') == P and 1 or 0)").Number, Is.EqualTo(4));
            Assert.That(two.DoString("return P.mark == nil and mark == nil and P.encode ~= nil").Boolean, Is.True);
            for (int i = 0; i < 2; i++) Assert.That(one.DoString("local sum = 0 for i = 1, 3 do sum = sum + i end return sum").Number, Is.EqualTo(6));
            Assert.Throws<ScriptRuntimeException>(() => two.DoString("require('lib.nothing')"));
        }
    }
}
