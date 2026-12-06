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
            using (new BackendForThisBuild(Environment.GetEnvironmentVariable("FFXU_BACKEND")))
                report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { "Assets/Scenes/Boot.unity" },
                    locationPathName = Path.Combine(directory, filename),
                    target = target,
                    options = BuildOptions.StrictMode,
                    extraScriptingDefines = Environment.GetEnvironmentVariable("FFXU_RELEASE") == "1"
                        ? new[] { "FFXU_RELEASE" } : Array.Empty<string>()
                });
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException($"FFXU build {platform}: {report.summary.result} ({report.summary.totalErrors} errors)");
            Debug.Log($"FFXU build {platform}: {report.summary.result} ({report.summary.totalErrors} errors)");
            WriteBuildInfo(directory, platform);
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

        public static void ConfigureSplash() => Run(() =>
        {
            PlayerSettings.SplashScreen.show = false;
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
            var settings = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
            Debug.Log($"FFXU settings: company={PlayerSettings.companyName}; product={PlayerSettings.productName}; " +
                $"colorSpace={PlayerSettings.colorSpace}; window={PlayerSettings.defaultScreenWidth}x{PlayerSettings.defaultScreenHeight} " +
                $"{PlayerSettings.fullScreenMode}; resizable={PlayerSettings.resizableWindow}; " +
                $"runInBackground={PlayerSettings.runInBackground}; splash={PlayerSettings.SplashScreen.show}; " +
                $"backend={PlayerSettings.GetScriptingBackend(standalone)}; api={ApiProfile(standalone)}; " +
                $"activeInputHandler={settings.FindProperty("activeInputHandler").intValue} (0=old, 1=new, 2=both); " +
                $"stripEngineCode={PlayerSettings.stripEngineCode}");
            foreach (BuildTarget target in new[] { BuildTarget.StandaloneWindows64, BuildTarget.StandaloneLinux64 })
                Debug.Log($"FFXU graphics {target}: automatic={PlayerSettings.GetUseDefaultGraphicsAPIs(target)}; " +
                    string.Join(", ", PlayerSettings.GetGraphicsAPIs(target)));
        }
    }
}
