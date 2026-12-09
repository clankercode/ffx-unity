using System;
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B181 (battle-visuals-2): decoding and opacity interpolation for VFX-drawn / mesh-alpha
    /// characters (aeon KO, dismiss and summon via <c>opu_mdc</c>).
    /// </summary>
    public sealed class BattleVfxActorDrawsTests
    {
        private static byte[] Encode(uint update, params (ushort slot, ushort flags, float alpha)[] entries)
        {
            var buf = new byte[12 + entries.Length * 8];
            buf[0] = (byte)'V'; buf[1] = (byte)'F'; buf[2] = (byte)'X'; buf[3] = (byte)'A';
            BitConverter.GetBytes(update).CopyTo(buf, 4);
            BitConverter.GetBytes(entries.Length).CopyTo(buf, 8);
            for (int i = 0; i < entries.Length; i++)
            {
                int at = 12 + i * 8;
                BitConverter.GetBytes(entries[i].slot).CopyTo(buf, at);
                BitConverter.GetBytes(entries[i].flags).CopyTo(buf, at + 2);
                BitConverter.GetBytes(entries[i].alpha).CopyTo(buf, at + 4);
            }
            return buf;
        }

        [Test]
        public void AeonKoFadesSmoothlyInsteadOfDisappearingInOneFrame()
        {
            var draws = new VfxActorDraws();
            ushort flags = VfxActorDraws.FlagVfxDrawn | VfxActorDraws.FlagHasMeshAlpha;

            // First KO update: actor was normally drawn on previous update (no VFX entry), now VFX-drawn at alpha 0.8.
            var u1 = Encode(100, (4, flags, 0.8f));
            draws.LoadForTest(u1, u1.Length);
            Assert.That(draws.IsDrawn(4), Is.True);
            Assert.That(draws.IsDrawn(5), Is.False);
            Assert.That(draws.Opacity(4, prevShown: true, blend: 0.5f, cut: false), Is.EqualTo(0.9f).Within(1e-5f));
            Assert.That(draws.Opacity(4, prevShown: true, blend: 1f, cut: true), Is.EqualTo(0.8f).Within(1e-5f), "cut uses current alpha directly");

            // Mid-fade update: 0.8 -> 0.4.
            var u2 = Encode(101, (4, flags, 0.4f));
            draws.LoadForTest(u2, u2.Length, u1, u1.Length);
            Assert.That(draws.IsDrawn(4), Is.True);
            Assert.That(draws.WasDrawn(4), Is.True);
            Assert.That(draws.Opacity(4, prevShown: true, blend: 0.5f, cut: false), Is.EqualTo(0.6f).Within(1e-5f));

            // Final update: opu_mdc clamps 0 to 0.0001f -> treated as 0f, interpolating down from 0.4.
            var u3 = Encode(102, (4, flags, 0.0001f));
            draws.LoadForTest(u3, u3.Length, u2, u2.Length);
            Assert.That(draws.Opacity(4, prevShown: true, blend: 0.5f, cut: false), Is.EqualTo(0.2f).Within(1e-5f));
            Assert.That(draws.Opacity(4, prevShown: true, blend: 1f, cut: false), Is.EqualTo(0f).Within(1e-5f));
        }

        [Test]
        public void AeonSummonFadeInDoesNotFlashOpaqueOnFirstFrame()
        {
            var draws = new VfxActorDraws();
            ushort flags = VfxActorDraws.FlagVfxDrawn | VfxActorDraws.FlagHasMeshAlpha;

            // First summon update: actor was not shown on previous update, starts at 0.0001f -> must stay 0, not lerp from 1.
            var u1 = Encode(200, (4, flags, 0.0001f));
            draws.LoadForTest(u1, u1.Length);
            Assert.That(draws.Opacity(4, prevShown: false, blend: 0.25f, cut: false), Is.EqualTo(0f).Within(1e-5f));

            // Next summon update: 0 -> 0.25.
            var u2 = Encode(201, (4, flags, 0.25f));
            draws.LoadForTest(u2, u2.Length, u1, u1.Length);
            Assert.That(draws.Opacity(4, prevShown: true, blend: 0.5f, cut: false), Is.EqualTo(0.125f).Within(1e-5f));

            // Summon finishes and normal draw resumes (empty VFX buffer): smoothly finishes fading to 1.
            var u3 = Array.Empty<byte>();
            draws.LoadForTest(u3, 0, u2, u2.Length);
            Assert.That(draws.IsDrawn(4), Is.False);
            Assert.That(draws.Opacity(4, prevShown: true, blend: 0.5f, cut: false), Is.EqualTo(0.625f).Within(1e-5f));
        }

        [Test]
        public void ForeignOrTruncatedBuffersClearStateSafely()
        {
            var draws = new VfxActorDraws();
            var bad = new byte[] { (byte)'N', (byte)'O', (byte)'P', (byte)'E', 0, 0, 0, 0, 1, 0, 0, 0, 4, 0, 3, 0, 0, 0, 0, 0 };
            draws.LoadForTest(bad, bad.Length);
            Assert.That(draws.IsDrawn(4), Is.False);
            Assert.That(draws.Opacity(4, prevShown: true, blend: 0.5f, cut: false), Is.EqualTo(1f));
        }
    }
}
