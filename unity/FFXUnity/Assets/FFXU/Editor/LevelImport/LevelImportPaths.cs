#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEngine;

namespace FFXU.Editor
{
    /// <summary>
    /// Lane R6: where the level import finds the importer and the game, and where it writes. Every path is resolved
    /// from the repository, the environment or <c>tools/find-game.sh</c>; nothing is hard-coded.
    /// </summary>
    internal static class LevelImportPaths
    {
        public static string ProjectRoot => Directory.GetParent(Application.dataPath)!.FullName;

        /// <summary>
        /// The repository holding this project: <c>Assets/../../..</c> for the project itself, three levels higher for
        /// <c>tools/unity.sh</c>'s mirror (<c>.scratch/unity-mirror/FFXUnity</c>). The first folder upward with
        /// <c>tools/find-game.sh</c> and a <c>.git</c>.
        /// </summary>
        public static string RepoRoot()
        {
            for (var d = new DirectoryInfo(ProjectRoot); d != null; d = d.Parent)
            {
                string git = Path.Combine(d.FullName, ".git");
                if (File.Exists(Path.Combine(d.FullName, "tools", "find-game.sh")) && (Directory.Exists(git) || File.Exists(git)))
                    return d.FullName;
            }
            throw new InvalidOperationException("Level import: cannot find the repository above " + ProjectRoot);
        }

        /// <summary>The main tree (the common git directory's parent), as <c>tools/shared.sh</c>; <paramref name="root"/> when git can't say.</summary>
        public static string SharedRoot(string root)
        {
            try
            {
                var r = Run("git", new[] { "-C", root, "rev-parse", "--path-format=absolute", "--git-common-dir" }, null, 20_000);
                string common = r.Output.Trim();
                if (r.Code == 0 && common.Length > 0) return Directory.GetParent(common.TrimEnd('/', '\\'))!.FullName;
            }
            catch (Exception) { }
            return root;
        }

        /// <summary>
        /// <c>FFXU_IMPORT_BIN</c>, else the shared Cargo target's release <c>ffx-import</c> (the main tree's
        /// <c>.build/cargo-target</c>), else this checkout's.
        /// </summary>
        public static string ImporterBinary(string root)
        {
            string exe = Application.platform == RuntimePlatform.WindowsEditor ? "ffx-import.exe" : "ffx-import";
            string? env = Environment.GetEnvironmentVariable("FFXU_IMPORT_BIN");
            if (!string.IsNullOrEmpty(env))
            {
                if (!File.Exists(env)) throw new FileNotFoundException("Level import: FFXU_IMPORT_BIN names no file");
                return env!;
            }
            var tried = new List<string>();
            foreach (var r in new[] { SharedRoot(root), root })
            {
                string p = Path.Combine(r, ".build", "cargo-target", "release", exe);
                if (File.Exists(p)) return p;
                tried.Add(p);
            }
            throw new FileNotFoundException("Level import: no ffx-import binary (set FFXU_IMPORT_BIN, or build it: " +
                "cargo build --release -p ffx-import in native/); looked at " + string.Join(", ", tried));
        }

        /// <summary><c>FFX_GAME_DIR</c>, else what <c>tools/find-game.sh</c> prints; null when neither finds the game. Never logged.</summary>
        public static string? GameDir(string root)
        {
            string? env = Environment.GetEnvironmentVariable("FFX_GAME_DIR");
            if (!string.IsNullOrEmpty(env) && Directory.Exists(env)) return env;
            try
            {
                var r = Run("bash", new[] { Path.Combine(root, "tools", "find-game.sh") }, null, 30_000);
                string dir = r.Output.Trim();
                if (r.Code == 0 && dir.Length > 0 && Directory.Exists(dir)) return dir;
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>The import's folder: <c>&lt;repo&gt;/.scratch/level-import</c> (ignored by git).</summary>
        public static string DefaultOut(string root) => Path.Combine(root, ".scratch", "level-import");

        /// <summary>The room's census, written by <c>tools/foliage-census.py</c>.</summary>
        public static string CensusPath(string root, string room) => Path.Combine(root, ".scratch", "foliage", "census", room + ".json");

        /// <summary>Whether <paramref name="dir"/> is inside this project's <c>Assets/</c> (or is it).</summary>
        public static bool InsideAssets(string dir)
        {
            string assets = Path.GetFullPath(Application.dataPath).TrimEnd('/', '\\') + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(dir).TrimEnd('/', '\\') + Path.DirectorySeparatorChar;
            return full.StartsWith(assets, StringComparison.OrdinalIgnoreCase);
        }

        public readonly struct Result
        {
            public readonly int Code;
            public readonly string Output, Error;
            public Result(int code, string output, string error) { Code = code; Output = output; Error = error; }
        }

        /// <summary>Runs <paramref name="file"/> with <paramref name="args"/>, extra environment <paramref name="env"/>; ends it after <paramref name="timeoutMs"/>.</summary>
        public static Result Run(string file, IEnumerable<string> args, IDictionary<string, string>? env, int timeoutMs)
        {
            var info = new ProcessStartInfo(file, Join(args))
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            if (env != null) foreach (var kv in env) info.EnvironmentVariables[kv.Key] = kv.Value;
            using var p = Process.Start(info) ?? throw new InvalidOperationException("cannot start " + file);
            var output = p.StandardOutput.ReadToEndAsync();
            var error = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs))
            {
                try { p.Kill(); } catch (Exception) { }
                throw new TimeoutException($"{Path.GetFileName(file)} did not finish in {timeoutMs / 1000} s");
            }
            p.WaitForExit();
            return new Result(p.ExitCode, output.Result, error.Result);
        }

        private static string Join(IEnumerable<string> args)
        {
            var sb = new StringBuilder();
            foreach (var a in args)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append('"').Append(a.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append('"');
            }
            return sb.ToString();
        }
    }
}
