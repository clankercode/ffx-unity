// FFXU (lane B565 review): the planted loss stays a development tool: its gate, pinned.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class SelfTestGameOverGateTests
    {
        [Test]
        public void PlantedLossIsReachedOnlyByTheSharedWatchUnderSelfTestWipe()
        {
            // The gate, in code: the export is P/Invoked in Interop alone, no mod assembly calls the wrapper, the
            // one Runtime caller is the shared watch, and it reads `--selftest-wipe` first. A release-configured
            // game refuses before it asks native.
            const System.Reflection.BindingFlags all =
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.DeclaredOnly;
            System.Reflection.Assembly[] assemblies =
            {
                typeof(FFXU.Interop.FfxGame).Assembly,
                typeof(FFXU.Runtime.BuildFlavor).Assembly,
                typeof(FFXU.Modding.ModHost).Assembly,
            };
            var importers = new List<string>();
            foreach (var asm in assemblies)
                foreach (var type in asm.GetTypes())
                    foreach (var m in type.GetMethods(all))
                    {
                        var attr = (System.Runtime.InteropServices.DllImportAttribute)Attribute.GetCustomAttribute(
                            m, typeof(System.Runtime.InteropServices.DllImportAttribute));
                        if (attr == null) continue;
                        string entry = string.IsNullOrEmpty(attr.EntryPoint) ? m.Name : attr.EntryPoint;
                        if (entry == "ffxu_request_battle_lose") importers.Add(type.FullName + "." + m.Name);
                    }
            Assert.That(importers, Is.EqualTo(new[] { "FFXU.Interop.NativeMethods.ffxu_request_battle_lose" }));

            var target = typeof(FFXU.Interop.FfxGame).GetMethod(nameof(FFXU.Interop.FfxGame.RequestBattleLose));
            Assert.That(target, Is.Not.Null);
            foreach (var type in typeof(FFXU.Modding.ModHost).Assembly.GetTypes())
                foreach (var m in type.GetMethods(all))
                {
                    byte[]? il = m.GetMethodBody()?.GetILAsByteArray();
                    if (il == null) continue;
                    for (int i = 0; i + 4 < il.Length; i++)
                    {
                        if (il[i] != 0x28 && il[i] != 0x6f) continue;
                        try
                        {
                            if (m.Module.ResolveMethod(BitConverter.ToInt32(il, i + 1)) == target)
                                Assert.Fail("FFXU.Modding must not call FfxGame.RequestBattleLose (found in "
                                    + type.FullName + "." + m.Name + ")");
                        }
                        catch (ArgumentException) { }
                        catch (System.TypeLoadException) { }
                    }
                }

            string runtime = Path.GetFullPath(Path.Combine(Application.dataPath, "FFXU", "Runtime"));
            var callers = new List<string>();
            foreach (string file in Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories))
            {
                string raw = File.ReadAllText(file);
                int ask = raw.IndexOf(".RequestBattleLose(", System.StringComparison.Ordinal);
                if (ask < 0) continue;
                callers.Add(Path.GetRelativePath(runtime, file).Replace('\\', '/'));
                int gate = raw.IndexOf("\"selftest-wipe\"", System.StringComparison.Ordinal);
                Assert.That(gate, Is.GreaterThanOrEqualTo(0).And.LessThan(ask),
                    callers[callers.Count - 1] + " asks for a planted loss without reading --selftest-wipe first");
            }
            Assert.That(callers, Is.EqualTo(new[] { "SelfTests/SelfTestGameOverWatch.cs" }));

            using var releaseGame = new FFXU.Interop.FfxGame(allowDevBattleWin: false);
            Assert.That(releaseGame.RequestBattleLose(), Is.False, "a release-configured game refuses the planted loss");
        }

        [Test]
        public void LoseExportAgreesInHeaderInteropAndRust()
        {
            // Name and shape in the three places a C export is written down.
            // The checkout's root is the first folder above the project that holds the header: tools/unity.sh and
            // tools/release.sh run the tests in a mirror under .scratch/unity-mirror/, where a fixed "../../.."
            // from Assets lands inside .scratch.
            string root = "";
            for (var dir = new DirectoryInfo(Application.dataPath); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "native", "include", "ffx_unity_core.h")))
                {
                    root = dir.FullName;
                    break;
                }
            }
            Assert.That(root, Is.Not.Empty, "native/include/ffx_unity_core.h not found above " + Application.dataPath);
            string Read(string rel)
            {
                string path = Path.Combine(root, rel);
                Assert.That(File.Exists(path), Is.True, path);
                return File.ReadAllText(path);
            }
            Assert.That(Read("native/include/ffx_unity_core.h"),
                Does.Contain("int32_t ffxu_request_battle_lose(ffxu_game *g);"));
            // The interop file is read from this project's own Assets: on a remote editor host the project is not
            // at unity/FFXUnity under the root (tools/unity.sh sends it to <dir>/project).
            string interop = Path.Combine(Application.dataPath, "FFXU", "Interop", "NativeMethods.cs");
            Assert.That(File.Exists(interop), Is.True, interop);
            Assert.That(File.ReadAllText(interop),
                Does.Contain("internal static extern int ffxu_request_battle_lose(IntPtr g);"));
            Assert.That(Read("native/ffx-unity-core/src/abi/core.rs"),
                Does.Contain("pub unsafe extern \"C\" fn ffxu_request_battle_lose(g: *mut Game) -> i32"));
        }
    }
}
