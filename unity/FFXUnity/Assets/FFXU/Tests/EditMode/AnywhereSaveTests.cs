using System;
using System.IO;
using FFXU.Runtime.Saves;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class AnywhereSaveTests
    {
        [Test]
        public void QuickRotationLeavesTenAndDoesNotRemoveKeptSaves()
        {
            var root = Path.Combine(Path.GetTempPath(), "ffxu-saves-" + Guid.NewGuid().ToString("N"));
            try
            {
                var library = new SaveLibrary(root);
                var game = new byte[0x6900];
                var one = library.Save(game, "{\"map\":70}", null, "Besaid", true);
                for (var i = 0; i < 11; ++i)
                    library.Save(game, "{\"map\":70}", null, "Quick " + i, false);
                var entries = library.Read();
                Assert.That(entries, Has.Count.EqualTo(11));
                Assert.That(entries.Exists(e => e.Id == one.Id && e.Kept), Is.True);
                Assert.That(entries.Exists(e => e.Label == "Quick 0"), Is.False);
                Assert.That(entries.Exists(e => e.Label == "Quick 10"), Is.True);
                Assert.Throws<InvalidDataException>(() => library.Save(new byte[1], "{}", null, "Broken", false));
                Assert.That(library.Read(), Has.Count.EqualTo(11));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }
    }
}
