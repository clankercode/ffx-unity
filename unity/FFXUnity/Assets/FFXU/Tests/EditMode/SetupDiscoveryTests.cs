using System;
using System.IO;
using System.Linq;
using FFXU.Runtime.Setup;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class SetupDiscoveryTests
    {
        [Test]
        public void LibrariesReadCurrentAndLegacyLayoutsWithoutReadingNestedPaths()
        {
            const string text = @"// Steam libraries
                ""libraryfolders"" {
                    ""0"" { ""path"" ""D:\\Steam Library"" ""apps"" { ""path"" ""ignored"" } }
                    ""1"" ""/mnt/Steam Library""
                    ""2"" { ""path"" ""/a/quoted\""folder"" }
                }";
            Assert.That(SetupDiscovery.LibraryPaths(text), Is.EqualTo(new[] {
                @"D:\Steam Library", "/mnt/Steam Library", "/a/quoted\"folder"
            }));
        }

        [TestCase(@"""AppState"" { ""installdir"" ""FFX & X-2"" }", "FFX & X-2")]
        [TestCase(@"""AppState"" { ""installdir"" ""../outside"" }", null)]
        [TestCase(@"""AppState"" { ""installdir"" ""C:\\outside"" }", null)]
        [TestCase(@"""AppState"" { ""installdir"" ""unfinished""", null)]
        public void ManifestMustNameOneDirectChild(string text, string expected) =>
            Assert.That(SetupDiscovery.InstallDirectory(text), Is.EqualTo(expected));

        [Test]
        public void SearchKeepsPriorityFailuresAndAllSteamCopies()
        {
            var temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            try
            {
                var cli = Path.Combine(temp, "missing");
                var env = MakeGame(Path.Combine(temp, "env"));
                var saved = MakeGame(Path.Combine(temp, "saved"));
                var steam = Path.Combine(temp, "steam");
                var other = Path.Combine(temp, "other library");
                var first = MakeLibrary(steam);
                var second = MakeLibrary(other);
                File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"),
                    $"\"libraryfolders\" {{ \"0\" \"{Escape(steam)}\" \"1\" {{ \"path\" \"{Escape(other)}\" }} }}");
                var candidates = SetupDiscovery.Search(cli, env, saved, new[] { steam }).ToArray();
                Assert.That(candidates.Select(candidate => candidate.Path), Is.EqualTo(new[] { cli, env, saved, first, second }));
                Assert.That(candidates.Select(candidate => candidate.Missing), Is.EqualTo(new[] { "FFX.exe", null, null, null, null }));
                File.Delete(Path.Combine(env, "data", "FFX_Data.vbf"));
                Assert.That(SetupDiscovery.MissingFile(env), Is.EqualTo("data/FFX_Data.vbf"));
            }
            finally { Directory.Delete(temp, true); }
        }

        [Test]
        public void InvalidSetupIsIgnoredAndSavingReplacesThePreviousChoice()
        {
            var temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            try
            {
                Assert.That(SetupChoice.Load(temp), Is.Null);
                new SetupChoice { gameDirectory = Path.Combine(temp, "first"), cacheFormat = 6, language = "en" }.Save(temp);
                new SetupChoice { gameDirectory = Path.Combine(temp, "second"), cacheFormat = 7, language = "jp" }.Save(temp);
                var choice = SetupChoice.Load(temp);
                Assert.That((choice.gameDirectory, choice.cacheFormat, choice.language), Is.EqualTo((Path.Combine(temp, "second"), 7, "jp")));
                Assert.That(Directory.GetFiles(temp), Has.Length.EqualTo(1));
                File.WriteAllText(Path.Combine(temp, "setup.json"), "{ bad json");
                Assert.That(SetupChoice.Load(temp), Is.Null);
            }
            finally { Directory.Delete(temp, true); }
        }

        private static string Escape(string path) => path.Replace("\\", "\\\\");
        private static string MakeLibrary(string library)
        {
            var steamapps = Path.Combine(library, "steamapps");
            var dir = MakeGame(Path.Combine(steamapps, "common", "FFX"));
            File.WriteAllText(Path.Combine(steamapps, "appmanifest_359870.acf"), "\"AppState\" { \"installdir\" \"FFX\" }");
            return dir;
        }
        private static string MakeGame(string path)
        {
            Directory.CreateDirectory(Path.Combine(path, "data"));
            File.WriteAllText(Path.Combine(path, "FFX.exe"), "fake exe");
            File.WriteAllText(Path.Combine(path, "data", "FFX_Data.vbf"), "fake archive");
            return path;
        }
    }
}
