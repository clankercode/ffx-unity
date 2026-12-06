using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;

namespace FFXU.Editor
{
    /// <summary>
    /// Lane B78 (IL2CPP trial): lets the Linux IL2CPP build start without Unity's sysroot packages
    /// (com.unity.toolchain.linux-x86_64-linux, com.unity.sdk.linux-x86_64), which need a Hub sign-in to download.
    /// Unity's Linux build checks that a <see cref="Sysroot"/> subclass exists for the target and for the host
    /// toolchain (SysrootManager finds them through TypeCache); these two pass that check. The compile itself then uses
    /// the LLVM and glibc 2.35 sysroot that IL2CPP's build (Bee) downloads from Unity's public artifact server into
    /// ~/.local/share/unity3d/cache/sysroots, no sign-in. Both classes are inert unless FFXU_IL2CPP_TOOLCHAIN names an
    /// existing folder: tools/unity.sh sets it only for FFXU_BACKEND=il2cpp, with lib/ holding a libxml2.so.2 link
    /// that the pinned ld.lld needs (put on LD_LIBRARY_PATH).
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

    /// <summary>The target sysroot entry (Linux x86_64). Its path isn't used: Bee picks its own pinned sysroot.</summary>
    public sealed class Il2CppHostLinuxSysroot : Sysroot
    {
        public override string Name => "ffxu-host-linux-x86_64-sysroot";
        public override string HostPlatform => "";
        public override string HostArch => "";
        public override string TargetPlatform => "linux";
        public override string TargetArch => "x86_64";
        public override bool Initialize() => Il2CppHostToolchainFolder.Root != null;
        public override IEnumerable<string> GetIl2CppArguments() { yield break; }
        public override string GetSysrootPath() =>
            Path.Combine(Il2CppHostToolchainFolder.Root ?? "", "sdk", Il2CppHostToolchainFolder.Triple, "sysroot");
        public override string GetToolchainPath() => null;
        public override string GetIl2CppCompilerFlags() => "";
        public override string GetIl2CppLinkerFlags() => "";
    }

    /// <summary>The host toolchain entry (Linux x86_64 host, Linux target). Bee uses its own pinned LLVM.</summary>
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
