using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;

namespace FFXU.Editor
{
    /// <summary>
    /// Lane B78 (IL2CPP trial): the Linux IL2CPP build's toolchain and sysroot without Unity's packages
    /// (com.unity.toolchain.linux-x86_64-linux, com.unity.sdk.linux-x86_64) in the project's manifest. Those packages
    /// need a Hub sign-in to download; all they do is unpack their payloads (Unity's pinned LLVM 15 and a glibc 2.35
    /// sysroot) into Unity's sysroot cache (~/.local/share/unity3d/cache/sysroots, or UNITY_SYSROOT_CACHE) and point
    /// the build at them. Unity's Linux build finds toolchains as <see cref="Sysroot"/> subclasses (SysrootManager,
    /// through TypeCache): these two point at the payloads already in that cache, with the same linker flags as
    /// Unity's toolchain package (its ld.lld, a static libstdc++). Both are inert unless tools/unity.sh sets
    /// FFXU_IL2CPP_TOOLCHAIN (FFXU_BACKEND=il2cpp only), FFXU_IL2CPP_LLVM and FFXU_IL2CPP_SDK; unity.sh refuses the
    /// build when the cache doesn't hold the payloads, and its lib/ holds a libxml2.so.2 link that the pinned ld.lld
    /// needs on newer distributions (put on LD_LIBRARY_PATH).
    /// </summary>
    internal static class Il2CppHostToolchainFolder
    {
        internal const string Triple = "x86_64-unity-linux-gnu";

        private static string Folder(string variable)
        {
            string path = Environment.GetEnvironmentVariable(variable);
            return string.IsNullOrEmpty(path) || !Directory.Exists(path) ? null : path;
        }

        /// <summary>The LLVM payload (bin/clang++, bin/ld.lld), or null when the build isn't an FFXU IL2CPP one.</summary>
        internal static string Llvm => Folder("FFXU_IL2CPP_TOOLCHAIN") == null ? null : Folder("FFXU_IL2CPP_LLVM");

        /// <summary>The glibc sysroot payload (holds Triple/sysroot), or null when the build isn't an FFXU IL2CPP one.</summary>
        internal static string Sdk => Folder("FFXU_IL2CPP_TOOLCHAIN") == null ? null : Folder("FFXU_IL2CPP_SDK");
    }

    /// <summary>The target sysroot (Linux x86_64): Unity's glibc 2.35 payload in the sysroot cache.</summary>
    public sealed class Il2CppHostLinuxSysroot : Sysroot
    {
        public override string Name => "ffxu-host-linux-x86_64-sysroot";
        public override string HostPlatform => "";
        public override string HostArch => "";
        public override string TargetPlatform => "linux";
        public override string TargetArch => "x86_64";
        public override bool Initialize() => Il2CppHostToolchainFolder.Sdk != null;
        public override IEnumerable<string> GetIl2CppArguments() { yield break; }
        // The build passes --sysroot=<this> and --gcc-toolchain=<this path's grandparent> (the payload's root).
        public override string GetSysrootPath() =>
            Path.Combine(Il2CppHostToolchainFolder.Sdk ?? "", Il2CppHostToolchainFolder.Triple, "sysroot");
        public override string GetToolchainPath() => null;
        public override string GetIl2CppCompilerFlags() => "";
        public override string GetIl2CppLinkerFlags() => "";
    }

    /// <summary>The host toolchain (Linux x86_64 host, Linux target): Unity's LLVM 15 payload in the sysroot cache.</summary>
    public sealed class Il2CppHostLinuxToolchain : Sysroot
    {
        public override string Name => "ffxu-host-linux-x86_64-toolchain";
        public override string HostPlatform => "linux";
        public override string HostArch => "x86_64";
        public override string TargetPlatform => "linux";
        public override string TargetArch => "x86_64";
        public override bool Initialize() => Il2CppHostToolchainFolder.Llvm != null;
        public override IEnumerable<string> GetIl2CppArguments() { yield break; }
        public override string GetSysrootPath() => null;
        // The build runs <this>/bin/clang++.
        public override string GetToolchainPath() => Il2CppHostToolchainFolder.Llvm;
        public override string GetIl2CppCompilerFlags() => "";
        // As Unity's toolchain package: its own ld.lld, and libstdc++ linked in (the player needs none on the system).
        public override string GetIl2CppLinkerFlags() =>
            $"-fuse-ld=\"{Path.Combine(Il2CppHostToolchainFolder.Llvm ?? "", "bin", "ld.lld")}\" -static-libstdc++";
    }
}
