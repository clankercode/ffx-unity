using FFXU.Runtime.Effects;
using FFXU.Runtime.Media;
using NUnit.Framework;

/// <summary>Lane B163: the game's texture videos (the luca08 cafe screen drew white).</summary>
public sealed class TextureVideoTests
{
    [TestCase("../../../FFX_Data/GameData/PS3Data/Video/save22_480.webm", true)]
    [TestCase("SAVE22_480.WEBM", true)]
    [TestCase("../../../FFX_Data/GameData/PS3Data/Video/opn_us.webm", false)]
    [TestCase("bsc_jp.webm", false)]
    public void OnlyThe480MoviesAreTextureVideos(string name, bool texture) =>
        Assert.That(TextureVideo.IsTextureVideo(name), Is.EqualTo(texture));

    [Test]
    public void AVideoTextureDrawIsTexturedWithTheVideoForm()
    {
        // the luca08 capture: key 0x5bc:0x78, flags 0x40000 (no texture bit), technique 1, texture "VideoTexture"
        var d = new EffectDrawView.Draw { Key = 0x5bc00000078ul, Flags = 0x40000, Technique = 1, Texture = "VideoTexture", BlendAt = 0 };
        var blends = new byte[] { 1, 5, 6, 1, 2, 6, 1, 15 };
        var look = EffectDrawView.LookOf(d, blends);
        Assert.That(look.Textured, Is.True, "a white untextured quad was drawn before");
        Assert.That(look.Form, Is.EqualTo(EffectDrawView.VideoForm));
        Assert.That(EffectDrawView.VideoTextureName, Is.EqualTo(TextureVideo.EffectTextureName));
    }

    [Test]
    public void OtherUntexturedDrawsKeepTheirForm()
    {
        var d = new EffectDrawView.Draw { Flags = 0x40000, Technique = 1, Texture = "", BlendAt = 0 };
        var look = EffectDrawView.LookOf(d, new byte[] { 1, 5, 6, 1, 2, 6, 1, 15 });
        Assert.That(look.Textured, Is.False);
        Assert.That(look.Form, Is.EqualTo(3));
    }
}
