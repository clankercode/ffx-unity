using System;
using System.IO;
using FFXU.Runtime.Media;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class MediaRegistrationTests
    {
        private string _dir = "";

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-media-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_dir, "pack"));
            Directory.CreateDirectory(Path.Combine(_dir, "pack-other"));
            AudioReplacements.AllowedRoots.Clear();
            AudioReplacements.Enabled = true;
        }

        [TearDown]
        public void RemoveFolder()
        {
            AudioReplacements.AllowedRoots.Clear();
            AudioReplacements.Enabled = true;
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        /// <summary>An empty synthetic file (never game data).</summary>
        private string File(string relative)
        {
            string path = Path.Combine(_dir, relative);
            System.IO.File.WriteAllBytes(path, Array.Empty<byte>());
            return path;
        }

        [Test]
        public void RemovingAnOverrideRestoresTheEarlierRegistration()
        {
            var original = AudioClip.Create("synthetic-original", 8, 1, 48000, false);
            var overlay = AudioClip.Create("synthetic-overlay", 8, 1, 48000, false);
            try
            {
                using var first = AudioReplacements.Register(AudioKind.Sfx, 99, original);
                using (AudioReplacements.Register(AudioKind.Sfx, 99, overlay))
                {
                    Assert.AreSame(overlay, AudioReplacements.Find(AudioKind.Sfx, 99).Clip);
                    Assert.IsNull(AudioReplacements.Find(AudioKind.Voice, 99));
                }
                Assert.AreSame(original, AudioReplacements.Find(AudioKind.Sfx, 99).Clip);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(original);
                UnityEngine.Object.DestroyImmediate(overlay);
            }
        }

        [Test]
        public void MovieFilesMustBeLocalExistingVideos()
        {
            string ok = File("pack/synthetic.webm");
            File("pack/synthetic.txt");
            Assert.Throws<ArgumentException>(() => AudioReplacements.RegisterMovieFile("synthetic", @"\\server\share\synthetic.webm"));
            Assert.Throws<ArgumentException>(() => AudioReplacements.RegisterMovieFile("synthetic", "//server/share/synthetic.webm"));
            Assert.Throws<ArgumentException>(() => AudioReplacements.RegisterMovieFile("synthetic", @"\\?\C:\synthetic.webm"));
            Assert.Throws<ArgumentException>(() => AudioReplacements.RegisterMovieFile("synthetic", @"\\.\C:\synthetic.webm"));
            Assert.Throws<ArgumentException>(() => AudioReplacements.RegisterMovieFile("synthetic", "pack/synthetic.webm"), "relative");
            Assert.Throws<ArgumentException>(() => AudioReplacements.RegisterMovieFile("synthetic", "C:synthetic.webm"), "drive-relative");
            Assert.Throws<ArgumentException>(() => AudioReplacements.RegisterMovieFile("synthetic", Path.Combine(_dir, "pack", "missing.webm")));
            Assert.Throws<ArgumentException>(() => AudioReplacements.RegisterMovieFile("synthetic", Path.Combine(_dir, "pack", "synthetic.txt")));
            Assert.Throws<ArgumentException>(() => AudioReplacements.RegisterMovieFile("synthetic", ""));
            foreach (var ext in new[] { ".WEBM", ".mp4", ".M4v", ".mov" })
            {
                string path = File("pack/case" + ext);
                using var token = AudioReplacements.RegisterMovieFile("case", path);
                Assert.AreEqual(Path.GetFullPath(path), AudioReplacements.FindMovie("case").LocalPath);
            }
            using (AudioReplacements.RegisterMovieFile("synthetic", ok))
                Assert.AreEqual(ok, AudioReplacements.FindMovie("synthetic").LocalPath);
        }

        [Test]
        public void MovieFilesStayInsideTheirRoot()
        {
            string root = Path.Combine(_dir, "pack");
            string inside = File("pack/synthetic.webm");
            string sibling = File("pack-other/synthetic.webm");
            string escape = Path.Combine(root, "..", "pack-other", "synthetic.webm");
            using (AudioReplacements.RegisterMovieFile("synthetic", inside, root: root))
                Assert.AreEqual(inside, AudioReplacements.FindMovie("synthetic").LocalPath);
            Assert.Throws<ArgumentException>(() => AudioReplacements.RegisterMovieFile("synthetic", sibling, root: root), "a sibling prefix");
            Assert.Throws<ArgumentException>(() => AudioReplacements.RegisterMovieFile("synthetic", escape, root: root), "..");
            AudioReplacements.AllowedRoots.Add(root + Path.DirectorySeparatorChar);
            Assert.Throws<ArgumentException>(() => AudioReplacements.RegisterMovieFile("synthetic", sibling));
            using (AudioReplacements.RegisterMovieFile("synthetic", inside))
                Assert.AreEqual(inside, AudioReplacements.FindMovie("synthetic").LocalPath);
        }

        [Test]
        public void FindMovieMatchesExactNamesThenTheLanguageStem()
        {
            string stem = File("pack/stem.webm"), us = File("pack/us.webm");
            using var neutral = AudioReplacements.RegisterMovieFile("synthetic", stem);
            Assert.AreEqual(stem, AudioReplacements.FindMovie("synthetic_us.webm").LocalPath, "the _us stem");
            Assert.AreEqual(stem, AudioReplacements.FindMovie("../Video/SYNTHETIC_jp.webm").LocalPath, "the _jp stem, any folder and case");
            Assert.IsNull(AudioReplacements.FindMovie("synthetic_fr.webm"), "only _us and _jp fall back");
            using (AudioReplacements.RegisterMovieFile("synthetic_us", us))
            {
                Assert.AreEqual(us, AudioReplacements.FindMovie("synthetic_us.webm").LocalPath, "an exact match first");
                Assert.AreEqual(stem, AudioReplacements.FindMovie("synthetic_jp.webm").LocalPath);
            }
            AudioReplacements.Enabled = false;
            Assert.IsNull(AudioReplacements.FindMovie("synthetic_us.webm"), "F8 off");
            AudioReplacements.Enabled = true;
            Assert.AreEqual(stem, AudioReplacements.FindMovie("synthetic_us.webm").LocalPath, "F8 on again");
        }
    }
}
