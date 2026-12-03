using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using FFXU.Game.Atel;
using FFXU.Game.Saves;
using Xunit;
using Xunit.Abstractions;

namespace FFXU.Game.Tests;

public sealed class CoreSaveFactAttribute : FactAttribute
{
    public CoreSaveFactAttribute()
    {
        if (GameData.GameDir() is null || Environment.GetEnvironmentVariable("FFXU_TEST_CORE_SAVE") != "1")
            Skip = "Set FFX_GAME_DIR and FFXU_TEST_CORE_SAVE=1 to generate a fresh sandbox save.";
    }
}

public sealed class CoreSaveTest(ITestOutputHelper output)
{
    [CoreSaveFact]
    public async Task RoundTripsSaveWrittenByCore()
    {
        string root = Environment.GetEnvironmentVariable("FFXU_REPO_ROOT") ?? throw new InvalidOperationException("Use tools/game.sh");
        var start = new ProcessStartInfo("python3") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("-I");
        start.ArgumentList.Add(Path.Combine(root, "game", "sandbox-save.py"));
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Cannot start the core save generator");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(90000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("The save generator did not finish in 90 seconds");
        }
        Assert.True(process.ExitCode == 0, await stderr);
        var bytes = File.ReadAllBytes((await stdout).Trim());
        using var input = new MemoryStream(bytes);
        var save = SaveFile.Read(input);
        Assert.True(save.HasValidChecksum);
        Assert.Equal((ushort)70, save.Map);
        Assert.Equal((ushort)118, save.StoryProgress);
        using var written = new MemoryStream();
        save.Write(written);
        Assert.Equal(bytes, written.ToArray());
        output.WriteLine($"Core-authored save: {bytes.Length} bytes, CRC valid, byte-exact rewrite");
    }
}
