using System;
using FFXU.Runtime.Media;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class MediaRegistrationTests
    {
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
    }
}
