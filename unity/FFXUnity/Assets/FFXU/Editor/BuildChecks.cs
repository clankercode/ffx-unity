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
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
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
