using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace FFXU.Editor
{
    public static class BuildChecks
    {
        private static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName;

        private static void Run(Action action)
        {
            try
            {
                action();
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        // Batch mode compiles on startup before invoking executeMethod. If startup
        // compilation fails this method may never run; unity.sh also checks the log.
        public static void CompileAll() => Run(() =>
        {
            if (EditorUtility.scriptCompilationFailed)
                throw new InvalidOperationException("Script compilation failed; see the Editor log.");
            Debug.Log("FFXU compile ok");
        });

        public static void BuildWindows64() => Run(() =>
            Build(BuildTarget.StandaloneWindows64, "win64", "FFXUnity.exe"));

        public static void BuildLinux64() => Run(() =>
            Build(BuildTarget.StandaloneLinux64, "linux64", "FFXUnity.x86_64"));

        private static void Build(BuildTarget target, string platform, string filename)
        {
            // FFXU_PLAYER_DIR: tools/unity.sh sets it (a mirrored project builds into the repository's .build/ too)
            string root = System.Environment.GetEnvironmentVariable("FFXU_PLAYER_DIR");
            string directory = Path.GetFullPath(string.IsNullOrEmpty(root)
                ? Path.Combine(ProjectRoot, "../..", ".build", "player", platform)
                : Path.Combine(root, platform));
            Directory.CreateDirectory(directory);
            BuildReport report;
            bool release = Environment.GetEnvironmentVariable("FFXU_RELEASE") == "1";
            using (new BackendForThisBuild(Environment.GetEnvironmentVariable("FFXU_BACKEND")))
            using (new PathMapForThisBuild(release ? ProjectRoot : null))
                report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { "Assets/Scenes/Boot.unity" },
                    locationPathName = Path.Combine(directory, filename),
                    target = target,
                    options = BuildOptions.StrictMode,
                    extraScriptingDefines = release ? new[] { "FFXU_RELEASE" } : Array.Empty<string>()
                });
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException($"FFXU build {platform}: {report.summary.result} ({report.summary.totalErrors} errors)");
            Debug.Log($"FFXU build {platform}: {report.summary.result} ({report.summary.totalErrors} errors)");
            WriteBuildInfo(directory, platform);
            if (target == BuildTarget.StandaloneLinux64)
                WriteLinuxDesktopEntry(directory);
        }

        /// <summary>
        /// Lane B450 exe-icon: <c>ffxu.desktop</c> and <c>ffxu.png</c> (256 px) beside the Linux player, so a launcher
        /// or file manager can show the icon. Every path in the .desktop is the INSTALLDIR placeholder: a desktop
        /// entry must carry absolute paths, but the build never knows (and must never bake in) an install location.
        /// Fill it at install time, run beside the player:
        ///   sed "s|INSTALLDIR|$PWD|g" ffxu.desktop > "${XDG_DATA_HOME:-$HOME/.local/share}/applications/ffxu.desktop"
        /// </summary>
        private static void WriteLinuxDesktopEntry(string directory)
        {
            try
            {
                string source = Path.Combine(ProjectRoot, "Assets/FFXU/Branding/FFXUIcon.png");
                if (!File.Exists(source))
                {
                    Debug.LogWarning("FFXU desktop entry: no icon at Assets/FFXU/Branding/FFXUIcon.png; skipped");
                    return;
                }
                WriteScaledPng(source, Path.Combine(directory, "ffxu.png"), 256);
                File.WriteAllText(Path.Combine(directory, "ffxu.desktop"),
                    "[Desktop Entry]\n" +
                    "Type=Application\n" +
                    "Name=FFX Unity\n" +
                    "Comment=FINAL FANTASY X HD Remaster ported to Unity (fan project)\n" +
                    "Exec=INSTALLDIR/FFXUnity.x86_64\n" +
                    "Path=INSTALLDIR\n" +
                    "Icon=INSTALLDIR/ffxu.png\n" +
                    "Categories=Game;\n" +
                    "# INSTALLDIR is a placeholder; a desktop entry's paths must be absolute. To install,\n" +
                    "# run this beside the player and copy the result into an applications directory:\n" +
                    "#   sed \"s|INSTALLDIR|$PWD|g\" ffxu.desktop\n");
                Debug.Log("FFXU desktop entry written beside the Linux player");
            }
            catch (Exception error) { Debug.LogWarning($"FFXU desktop entry not written: {error.Message}"); }
        }

        /// <summary>Box-average downscale, CPU only (a batch build has no graphics context), then PNG.</summary>
        private static void WriteScaledPng(string source, string destination, int size)
        {
            // LoadImage decodes into a fresh readable texture, so the importer's unreadable setting does not matter.
            var decodedTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            var scaledTexture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            try
            {
                if (!decodedTexture.LoadImage(File.ReadAllBytes(source)))
                    throw new InvalidOperationException($"could not decode {source}");
                Color32[] sourcePixels = decodedTexture.GetPixels32();
                int width = decodedTexture.width, height = decodedTexture.height;
                var pixels = new Color32[size * size];
                for (int y = 0; y < size; y++)
                {
                    int sy0 = Math.Min(y * height / size, height - 1);
                    int sy1 = Math.Max((y + 1) * height / size, sy0 + 1);
                    for (int x = 0; x < size; x++)
                    {
                        int sx0 = Math.Min(x * width / size, width - 1);
                        int sx1 = Math.Max((x + 1) * width / size, sx0 + 1);
                        int r = 0, g = 0, b = 0, a = 0, count = 0;
                        for (int sy = sy0; sy < sy1; sy++)
                        {
                            int row = sy * width;
                            for (int sx = sx0; sx < sx1; sx++)
                            {
                                Color32 c = sourcePixels[row + sx];
                                r += c.r; g += c.g; b += c.b; a += c.a; count++;
                            }
                        }
                        pixels[y * size + x] = new Color32((byte)(r / count), (byte)(g / count),
                            (byte)(b / count), (byte)(a / count));
                    }
                }
                scaledTexture.SetPixels32(pixels);
                scaledTexture.Apply();
                File.WriteAllBytes(destination, scaledTexture.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(decodedTexture);
                UnityEngine.Object.DestroyImmediate(scaledTexture);
            }
        }

        /// <summary>
        /// FFXU_BACKEND=il2cpp (lane B78): this one build uses IL2CPP (Release C++, Minimal managed stripping); the
        /// project's own settings, saved in ProjectSettings.asset, stay Mono and are put back when the build ends, so
        /// other builds, lanes and tools/release.sh are unchanged. Empty or "mono": the project's settings as they are.
        /// </summary>
        private sealed class BackendForThisBuild : IDisposable
        {
            private static readonly NamedBuildTarget Standalone = NamedBuildTarget.Standalone;
            private readonly bool _changed;
            private readonly ScriptingImplementation _backend;
            private readonly ManagedStrippingLevel _stripping;
            private readonly Il2CppCompilerConfiguration _configuration;

            internal BackendForThisBuild(string name)
            {
                switch ((name ?? "").Trim().ToLowerInvariant())
                {
                    case "":
                    case "mono":
                        return;
                    case "il2cpp":
                        break;
                    default:
                        throw new ArgumentException($"FFXU_BACKEND={name}: use mono or il2cpp");
                }
                _backend = PlayerSettings.GetScriptingBackend(Standalone);
                _stripping = PlayerSettings.GetManagedStrippingLevel(Standalone);
                _configuration = PlayerSettings.GetIl2CppCompilerConfiguration(Standalone);
                _changed = true;
                PlayerSettings.SetScriptingBackend(Standalone, ScriptingImplementation.IL2CPP);
                PlayerSettings.SetManagedStrippingLevel(Standalone, ManagedStrippingLevel.Minimal);
                PlayerSettings.SetIl2CppCompilerConfiguration(Standalone, Il2CppCompilerConfiguration.Release);
                Debug.Log("FFXU backend: IL2CPP for this build (Release, Minimal stripping)");
            }

            public void Dispose()
            {
                if (!_changed) return;
                PlayerSettings.SetScriptingBackend(Standalone, _backend);
                PlayerSettings.SetManagedStrippingLevel(Standalone, _stripping);
                PlayerSettings.SetIl2CppCompilerConfiguration(Standalone, _configuration);
                AssetDatabase.SaveAssets();
                Debug.Log($"FFXU backend: restored {_backend}");
            }
        }

        /// <summary>
        /// Release builds (FFXU_RELEASE=1, tools/package.sh): the C# compiler maps the project folder to "." so no
        /// build machine path is baked into a shipped player: not in the Mono DLLs' PDB path, not in the strings
        /// [CallerFilePath] leaves in the code (IL2CPP copies those into global-metadata.dat). Unity's own packages
        /// are compiled with the same mapping. The project's settings are put back when the build ends.
        /// </summary>
        private sealed class PathMapForThisBuild : IDisposable
        {
            private static readonly NamedBuildTarget Standalone = NamedBuildTarget.Standalone;
            private readonly string[] _arguments;

            internal PathMapForThisBuild(string projectRoot)
            {
                if (string.IsNullOrEmpty(projectRoot)) return;
                _arguments = PlayerSettings.GetAdditionalCompilerArguments(Standalone) ?? Array.Empty<string>();
                var mapped = new string[_arguments.Length + 1];
                Array.Copy(_arguments, mapped, _arguments.Length);
                mapped[_arguments.Length] = $"-pathmap:\"{projectRoot}\"=.";
                PlayerSettings.SetAdditionalCompilerArguments(Standalone, mapped);
                Debug.Log($"FFXU release: C# paths under {projectRoot} compiled as \".\"");
            }

            public void Dispose()
            {
                if (_arguments == null) return;
                PlayerSettings.SetAdditionalCompilerArguments(Standalone, _arguments);
                AssetDatabase.SaveAssets();
            }
        }

        /// <summary>
        /// Lane B111 (pause-info): <c>ffxu-build.txt</c> beside the player, for the in-game bug report: the build's number (the
        /// release's, from a <c>.build/release-NNN</c> folder; else "dev"), the commit built and whether the game's code was
        /// clean at HEAD. Best effort: a player without the file says "unknown".
        /// </summary>
        private static void WriteBuildInfo(string directory, string platform)
        {
            try
            {
                string number = "dev";
                var release = System.Text.RegularExpressions.Regex.Match(directory, @"release-(\d+)[/\\]");
                if (release.Success) number = release.Groups[1].Value;
                string commit = Git(ProjectRoot, "rev-parse --short=8 HEAD");
                string changes = Git(ProjectRoot, "status --porcelain --untracked-files=no -- Assets :/native");
                int dirty = 0;
                foreach (string line in changes.Split('\n')) if (line.Trim().Length != 0) dirty++;
                if (commit.Length == 0) commit = "unknown";
                File.WriteAllText(Path.Combine(directory, "ffxu-build.txt"),
                    $"number {number}\ncommit {commit}\ndirty {(dirty == 0 && commit != "unknown" ? "no" : "yes")}\nplatform {platform}\nbuilt {DateTime.UtcNow:yyyy-MM-dd'T'HH:mm:ss'Z'}\n");
            }
            catch (Exception error) { Debug.LogWarning($"FFXU build info not written: {error.Message}"); }
        }

        private static string Git(string directory, string arguments)
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "git", Arguments = arguments, WorkingDirectory = directory, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
            });
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(5000);
            return process.ExitCode == 0 ? output.Trim() : "";
        }

        public static void GenerateProjectFiles() => Run(() =>
        {
            // Use the SDK-style generator of the template's Visual Studio Editor
            // package on every OS, independent of the user's selected script editor.
            const string generatorNamespace = "Microsoft.Unity.VisualStudio.Editor.";
            const string generatorAssembly = ", Unity.VisualStudio.Editor";
            // The classic generator writes .sln; SDK style then replaces the
            // shared .csproj files and also writes its own .slnx.
            foreach (string name in new[] { "LegacyStyleProjectGeneration", "SdkStyleProjectGeneration" })
            {
                var type = Type.GetType(generatorNamespace + name + generatorAssembly, true);
                type.GetMethod("Sync").Invoke(Activator.CreateInstance(type), null);
            }
            if (!File.Exists(Path.Combine(ProjectRoot, "FFXUnity.sln")) ||
                !File.Exists(Path.Combine(ProjectRoot, "FFXU.Runtime.csproj")))
                throw new InvalidOperationException("Unity did not generate the solution and Runtime project.");
            Debug.Log("FFXU generated project files");
        });

        // Lane B450 exe-icon: the settings command also wires the application icon through the official
        // PlayerSettings API, so Unity itself writes the icon entry into ProjectSettings.asset (a hand-edited
        // icon reference does not resolve for PlayerSettings.GetIcons). Idempotent: it always sets the same
        // texture. Windows derives its exe icon resources, macOS its icns and Linux its UnityPlayer.png from
        // this one default icon at build time.
        public static void ConfigureSplash() => Run(() =>
        {
            PlayerSettings.SplashScreen.show = false;
            const string iconPath = "Assets/FFXU/Branding/FFXUIcon.png";
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(iconPath);
            if (icon != null)
                PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Application);
            else
                Debug.LogWarning($"FFXU settings: no application icon at {iconPath}");
            // 48 px and below read better from the small master (softer sea, lighter glow). Standalone slots of
            // those sizes get it. Every larger slot is set to the main icon explicitly: a null slot is not scaled
            // from the default icon, Unity fills it from the small one (the 256 px exe entry came out small-master).
            var small = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/FFXU/Branding/FFXUIconSmall.png");
            if (small != null && icon != null)
            {
                int[] sizes = PlayerSettings.GetIconSizes(NamedBuildTarget.Standalone, IconKind.Application);
                var slots = new Texture2D[sizes.Length];
                for (int i = 0; i < sizes.Length; i++)
                    slots[i] = sizes[i] <= 48 ? small : icon;
                PlayerSettings.SetIcons(NamedBuildTarget.Standalone, slots, IconKind.Application);
            }
            AssetDatabase.SaveAssets();
            PrintPlayerSettings();
        });

        public static void PrintSettings() => Run(PrintPlayerSettings);

        private static string ApiProfile(NamedBuildTarget target)
        {
            ApiCompatibilityLevel level = PlayerSettings.GetApiCompatibilityLevel(target);
            return level == ApiCompatibilityLevel.NET_Standard ? ".NET Standard 2.1" : level.ToString();
        }

        private static void PrintPlayerSettings()
        {
            var standalone = NamedBuildTarget.Standalone;
            var defaultIcon = PlayerSettings.GetIcons(NamedBuildTarget.Unknown, IconKind.Application);
            var settings = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
            Debug.Log($"FFXU settings: company={PlayerSettings.companyName}; product={PlayerSettings.productName}; " +
                $"colorSpace={PlayerSettings.colorSpace}; window={PlayerSettings.defaultScreenWidth}x{PlayerSettings.defaultScreenHeight} " +
                $"{PlayerSettings.fullScreenMode}; resizable={PlayerSettings.resizableWindow}; " +
                $"runInBackground={PlayerSettings.runInBackground}; splash={PlayerSettings.SplashScreen.show}; " +
                $"backend={PlayerSettings.GetScriptingBackend(standalone)}; api={ApiProfile(standalone)}; " +
                $"activeInputHandler={settings.FindProperty("activeInputHandler").intValue} (0=old, 1=new, 2=both); " +
                $"stripEngineCode={PlayerSettings.stripEngineCode}; " +
                $"defaultIcon={(defaultIcon != null && defaultIcon.Length > 0 && defaultIcon[0] != null ? AssetDatabase.GetAssetPath(defaultIcon[0]) : "unset")}");
            foreach (BuildTarget target in new[] { BuildTarget.StandaloneWindows64, BuildTarget.StandaloneLinux64 })
                Debug.Log($"FFXU graphics {target}: automatic={PlayerSettings.GetUseDefaultGraphicsAPIs(target)}; " +
                    string.Join(", ", PlayerSettings.GetGraphicsAPIs(target)));
        }
    }
}
