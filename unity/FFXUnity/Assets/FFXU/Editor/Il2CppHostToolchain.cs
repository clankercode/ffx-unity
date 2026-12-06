using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;

namespace FFXU.Editor
{
    /// <summary>
    /// Lane B78 (IL2CPP trial): the Linux IL2CPP build's C++ toolchain and sysroot taken from this machine instead of
    /// Unity's sysroot packages (com.unity.toolchain.linux-x86_64-linux, com.unity.sdk.linux-x86_64), which need a Hub
    /// sign-in to download. Unity finds toolchains as subclasses of <see cref="Sysroot"/> (SysrootManager). Both classes
    /// are inert unless FFXU_IL2CPP_TOOLCHAIN names the folder tools/unity.sh prepares for FFXU_BACKEND=il2cpp:
    /// <c>bin/</c> with clang, clang++, ld.lld and the llvm-* tools as wrappers over the host's, and
    /// <c>sdk/x86_64-unity-linux-gnu/sysroot</c> linking to <c>/</c>. A player built so links against the host's glibc;
    /// it's a trial build for the test boxes (same glibc), not a release.
    /// </summary>
    internal static class Il2CppHostToolchainFolder
    {
        internal const string Triple = "x86_64-unity-linux-gnu";

        internal static string Root
        {
            get
            {
                string root = Environment.GetEnvironmentVariable("FFXU_IL2CPP_TOOLCHAIN");
                return string.IsNullOrEmpty(root) || !Directory.Exists(root) ? null : root;
            }
        }
    }

    /// <summary>The target sysroot (Linux x86_64): the host's own root, through the folder's sysroot link.</summary>
    public sealed class Il2CppHostLinuxSysroot : Sysroot
    {
        public override string Name => "ffxu-host-linux-x86_64-sysroot";
        public override string HostPlatform => "";
        public override string HostArch => "";
        public override string TargetPlatform => "linux";
        public override string TargetArch => "x86_64";
        public override bool Initialize() => Il2CppHostToolchainFolder.Root != null;
        public override IEnumerable<string> GetIl2CppArguments() { yield break; }
        // IL2CPP's Linux build takes this path's grandparent as the SDK and reads <sdk>/<triple>/sysroot itself.
        public override string GetSysrootPath() =>
            Path.Combine(Il2CppHostToolchainFolder.Root ?? "", "sdk", Il2CppHostToolchainFolder.Triple, "sysroot");
        public override string GetToolchainPath() => null;
        public override string GetIl2CppCompilerFlags() => "";
        public override string GetIl2CppLinkerFlags() => "";
    }

    /// <summary>The host toolchain (Linux x86_64 host, Linux target): the folder's bin/ wrappers.</summary>
    public sealed class Il2CppHostLinuxToolchain : Sysroot
    {
        public override string Name => "ffxu-host-linux-x86_64-toolchain";
        public override string HostPlatform => "linux";
        public override string HostArch => "x86_64";
        public override string TargetPlatform => "linux";
        public override string TargetArch => "x86_64";
        public override bool Initialize() => Il2CppHostToolchainFolder.Root != null;
        public override IEnumerable<string> GetIl2CppArguments() { yield break; }
        public override string GetSysrootPath() => null;
        public override string GetToolchainPath() => Il2CppHostToolchainFolder.Root;
        public override string GetIl2CppCompilerFlags() => "";
        public override string GetIl2CppLinkerFlags() => "";
    }
}
