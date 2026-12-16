// FFXU (review B291, capture-helper): every ffx_unity_core entry point the C# side imports must be in the plug-in
// installed in Assets. B291's first live runs read nothing for a whole round because the installed plug-in was older
// than the lane (no ffxu_capture_record) and the reader's EntryPointNotFoundException catch hid it. The runtime now
// warns once (CaptureNativeTests); this test fails the check itself, for every import, before a player is built.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using FFXU.Interop;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class NativeExportsTests
    {
        private const string Library = "ffx_unity_core";
        private const int RtldNow = 2;

        [DllImport("libdl.so.2")] private static extern IntPtr dlopen(string file, int mode);
        [DllImport("libdl.so.2")] private static extern IntPtr dlsym(IntPtr handle, string name);
        [DllImport("libdl.so.2")] private static extern int dlclose(IntPtr handle);

        /// <summary>The entry point names of every <c>[DllImport("ffx_unity_core")]</c> in the interop assembly.</summary>
        internal static SortedSet<string> ImportedEntryPoints()
        {
            var names = new SortedSet<string>(StringComparer.Ordinal);
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            foreach (var type in typeof(FfxGame).Assembly.GetTypes())
                foreach (var method in type.GetMethods(all))
                {
                    var import = method.GetCustomAttribute<DllImportAttribute>();
                    if (import == null || !string.Equals(import.Value, Library, StringComparison.Ordinal)) continue;
                    names.Add(string.IsNullOrEmpty(import.EntryPoint) ? method.Name : import.EntryPoint);
                }
            return names;
        }

        [Test]
        public void TheInstalledPluginExportsEveryImportedEntryPoint()
        {
            if (Application.platform != RuntimePlatform.LinuxEditor) Assert.Ignore("checks the Linux plug-in");
            string plugin = Path.Combine(Application.dataPath, "FFXU", "Plugins", "Linux", "x86_64", "libffx_unity_core.so");
            if (!File.Exists(plugin)) Assert.Ignore("no native plug-in installed (tools/native.sh install-unity)");
            var names = ImportedEntryPoints();
            Assert.That(names, Does.Contain("ffxu_capture_record"), "the reflection finds the interop imports");
            IntPtr lib = dlopen(plugin, RtldNow);
            Assert.That(lib, Is.Not.EqualTo(IntPtr.Zero), "dlopen " + plugin);
            var missing = new List<string>();
            try
            {
                foreach (var name in names)
                    if (dlsym(lib, name) == IntPtr.Zero) missing.Add(name);
            }
            finally { dlclose(lib); }
            Assert.That(missing, Is.Empty,
                $"the installed plug-in lacks {missing.Count} of {names.Count} imported entry points; rebuild with "
                + "tools/native.sh build linux && tools/native.sh install-unity linux: " + string.Join(", ", missing));
        }

        /// <summary>
        /// Build 208: a merge put two constants between <c>ffxu_autobattle_state</c> and its <c>[DllImport]</c>. An
        /// <c>extern</c> with no import still compiles (warning CS0626), then every call throws "Method has zero rva",
        /// and a <c>catch (EntryPointNotFoundException)</c> doesn't catch it. With F4 auto-battle on, the battle HUD's
        /// tick failed every update and FFXU's own input switched off. This checks every FFXU assembly for such a method.
        /// </summary>
        [Test]
        public void EveryExternMethodHasAnImport()
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static
                | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            var bare = new List<string>();
            int checkedTypes = 0;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name = asm.GetName().Name;
                if (!name.StartsWith("FFXU", StringComparison.Ordinal)) continue;
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (ReflectionTypeLoadException e) { types = Array.FindAll(e.Types, t => t != null); }
                foreach (var type in types)
                {
                    checkedTypes++;
                    foreach (var method in type.GetMethods(all))
                    {
                        if (method.IsAbstract || (method.Attributes & MethodAttributes.PinvokeImpl) != 0) continue;
                        var impl = method.GetMethodImplementationFlags();
                        if ((impl & (MethodImplAttributes.InternalCall | MethodImplAttributes.Runtime)) != 0) continue;
                        if (method.GetMethodBody() == null) bare.Add(type.FullName + "." + method.Name);
                    }
                }
            }
            Assert.That(checkedTypes, Is.GreaterThan(100), "the FFXU assemblies are loaded");
            Assert.That(bare, Is.Empty, "extern methods with no [DllImport] (each call throws 'Method has zero rva'): "
                + string.Join(", ", bare));
        }
    }
}
