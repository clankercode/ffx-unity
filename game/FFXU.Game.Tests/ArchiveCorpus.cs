using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using FFXU.Game.Archive;
using FFXU.Game.Atel;
using FFXU.Game.Atel.Natives;
using FFXU.Game.Atel.Script;
using FFXU.Game.Atel.Text;
using FFXU.Game.Data;
using Xunit;
using Xunit.Abstractions;

namespace FFXU.Game.Tests;

public sealed class GameFactAttribute : FactAttribute
{
    public GameFactAttribute()
    {
        if (string.IsNullOrEmpty(GameData.GameDir())) Skip = "Set FFX_GAME_DIR to run the archive tests.";
    }
}

public sealed class ArchiveCorpus(ITestOutputHelper output)
{
    private static VbfArchive Open() => GameData.OpenArchive(GameData.GameDir()!);

    [GameFact]
    public void ArchiveAndScripts()
    {
        using var archive = Open();
        Assert.Equal(71979, archive.Entries.Count);
        var paths = GameData.AllScriptPaths(archive);
        Assert.Equal(1621, paths.Count);
        foreach (string path in paths)
        {
            byte[] bytes = archive.Read(path);
            var file = ScriptFile.Parse(bytes);
            var rebuilt = Assembly.Assemble(file.Script, Assembly.Disassemble(file.Script));
            Assert.True(bytes.AsSpan().SequenceEqual(file.ReplaceScript(rebuilt).Bytes), $"Assembly changed {path}");
        }
        var natives = NativeTables.Open(GameData.GameDir()!).All().Count();
        Assert.True(natives > 0);
        output.WriteLine($"{archive.Entries.Count} entries, {paths.Count} scripts, {natives} native slots with handlers");
    }

    [GameFact]
    public void KernelBattleAndMessageSweep()
    {
        using var archive = Open();
        var charsets = Charsets(archive);
        var schemaPaths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (language, charset) in charsets)
            foreach (var schema in KernelSchema.All)
            {
                var path = schema.ArchivePath(language);
                if (!schemaPaths.Add(path)) continue;
                var table = KernelTable.Parse(archive.Read(path));
                foreach (ushort id in table.Ids) table.ReadRecord(id, schema, charset);
            }

        // The Rust CLI exports only its named schemas. Other files in the kernel
        // directories use the same segmented envelope (including PS2 fallbacks).
        var otherKernelBlobs = new HashSet<string>(StringComparer.Ordinal)
        {
            EncounterTable.ArchivePath,
            "ffx_ps2/ffx/master/jppc/battle/kernel/item_get.bin",
            "ffx_ps2/ffx/master/jppc/battle/kernel/magic.bin",
            "ffx_ps2/ffx/master/new_chpc/battle/kernel/albhed.bin",
            "ffx_ps2/ffx/master/new_krpc/battle/kernel/albhed.bin",
        };
        var kernelDirectories = charsets.Keys.Select(l => $"new_{l.GameCode()}pc").Append("jppc")
            .Select(dir => $"ffx_ps2/ffx/master/{dir}/battle/kernel/").ToArray();
        int additionalKernel = 0;
        foreach (var entry in archive.Entries.Where(e => e.Path.EndsWith(".bin", StringComparison.Ordinal) &&
            kernelDirectories.Any(dir => e.Path.StartsWith(dir, StringComparison.Ordinal))))
        {
            if (schemaPaths.Contains(entry.Path) || otherKernelBlobs.Contains(entry.Path)) continue;
            Assert.NotEmpty(KernelTable.Parse(archive.Read(entry)).Ids);
            additionalKernel++;
        }
        Assert.Equal(256, schemaPaths.Count + additionalKernel);

        int monsters = 0, formations = 0, messages = 0, entries = 0, originals = 0;
        foreach (string path in GameData.AllScriptPaths(archive))
        {
            var (category, _) = GameData.Identify(path)!.Value;
            switch (category)
            {
                case ScriptCategory.Monster:
                    var monster = MonsterFile.Parse(archive.Read(path));
                    monster.ReadStats();
                    monster.ReadSpoils();
                    monsters++;
                    break;
                case ScriptCategory.Battle:
                    _ = FormationFile.Parse(archive.Read(path)).MonsterSlots;
                    formations++;
                    break;
                case ScriptCategory.Event:
                    if (ScriptMessages.OriginalTable(archive.Read(path)) is { } original)
                    {
                        foreach (var _ in ReadMessages(original, charsets[GameLanguage.Japanese])) entries++;
                        originals++;
                    }
                    break;
            }
        }
        var encounters = EncounterTable.Parse(archive.Read(EncounterTable.ArchivePath));
        Assert.NotEmpty(encounters.Fields);
        foreach (var (language, charset) in charsets)
        {
            int count = 0;
            foreach (var entry in MessagePaths(archive, language))
            {
                var table = MessageTable.Parse(archive.Read(entry));
                foreach (var _ in ReadMessages(table, charset)) entries++;
                count++;
            }
            Assert.True(count > 0, $"No messages for {language}");
            messages += count;
            output.WriteLine($"{language}: {count} localized message tables");
        }
        output.WriteLine($"{schemaPaths.Count + additionalKernel} segmented kernel variants ({schemaPaths.Count} schema-backed); {monsters} monsters; {formations} battle formations; " +
            $"{encounters.Fields.Count} encounter fields; {messages} localized + {originals} embedded tables ({entries} messages)");
    }

    [GameFact]
    public void RustOracle()
    {
        using var archive = Open();
        var charsets = Charsets(archive);
        string root = Environment.GetEnvironmentVariable("FFXU_REPO_ROOT") ?? throw new InvalidOperationException("Use tools/game.sh");
        string cli = Environment.GetEnvironmentVariable("FFX_RUST_CLI") ?? Path.Combine(root, ".build/cargo-target/release/ffx");
        Assert.True(File.Exists(cli), "Build ffx-cli first (see game/README.md) or set FFX_RUST_CLI.");
        var kernelCharset = charsets[GameLanguage.English];
        foreach (var schema in KernelSchema.All)
        {
            var table = KernelTable.Parse(archive.Read(schema.ArchivePath(GameLanguage.English)));
            string toml = Run(cli, new[] { "kernel", "export", schema.Name });
            CompareRows(cli: schema.Name, toml, "record", table.Ids.Select(id => table.ReadRecord(id, schema, kernelCharset)));
        }

        var scripts = Sample(GameData.AllScriptPaths(archive), 50);
        foreach (string path in scripts)
        {
            string rust = Run(cli, new[] { "script", "disasm", path });
            string csharp = Assembly.Disassemble(ScriptFile.Parse(archive.Read(path)).Script);
            Assert.True(AsmLines(rust).SequenceEqual(AsmLines(csharp)), $"Disassembly differs for {path}");
        }

        var messagePaths = charsets.Keys.SelectMany(l => MessagePaths(archive, l).Select(e => (Language: l, Entry: e))).ToArray();
        var messages = Sample(messagePaths, 20);
        foreach (var (language, entry) in messages)
        {
            string name = Path.GetFileNameWithoutExtension(entry.Path);
            string toml = Run(cli, new[] { "text", "export", "--lang", language.GameCode(), name });
            Assert.True(toml.StartsWith($"# {entry.Path}\n", StringComparison.Ordinal), $"Oracle selected another file for {name}");
            CompareRows(entry.Path, toml, "message", ReadMessages(MessageTable.Parse(archive.Read(entry)), charsets[language]));
        }
        output.WriteLine($"Matched Rust: {KernelSchema.All.Count} kernel schemas (all exported fields), {scripts.Length} scripts, {messages.Length} message tables");
    }

    private static void CompareRows(string cli, string toml, string table, IEnumerable<IReadOnlyDictionary<string, object>> expected)
    {
        // The reference emits TOML, including multiline and escaped strings. Use the standard parser
        // rather than reimplementing a subset; no extracted data is written to files.
        string json = Run("python3", new[] { "-I", "-c", "import sys,tomllib,json; json.dump(tomllib.loads(sys.stdin.read()),sys.stdout)", }, toml);
        using var doc = JsonDocument.Parse(json);
        var rows = doc.RootElement.GetProperty(table).EnumerateArray().ToArray();
        int i = 0;
        foreach (var row in expected)
        {
            Assert.True(i < rows.Length, $"Too few oracle rows in {cli}");
            var actual = rows[i].EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
            Assert.True(row.Count == actual.Count, $"Different field counts in {cli}, row {i}");
            foreach (var (key, value) in row)
            {
                Assert.True(actual.TryGetValue(key, out var item), $"Missing {key} in {cli}, row {i}");
                Assert.True(value is long n ? item.GetInt64() == n : item.GetString() == (string)value,
                    $"Different {key} in {cli}, row {i}");
            }
            i++;
        }
        Assert.True(i == rows.Length, $"Extra oracle rows in {cli}");
    }

    private static IEnumerable<string> AsmLines(string asm) => asm.Split('\n').Select(l => l.Split(';')[0].Trim()).Where(l => l.Length > 0);
    private static T[] Sample<T>(IReadOnlyList<T> sorted, int n) => Enumerable.Range(0, n).Select(i => sorted[i * (sorted.Count - 1) / (n - 1)]).ToArray();

    private static Dictionary<GameLanguage, Charset> Charsets(VbfArchive archive) => GameLanguages.All.ToDictionary(l => l,
        l => new Charset(archive.Read(l.CharsetPath()), l));

    private static IEnumerable<VbfEntry> MessagePaths(VbfArchive archive, GameLanguage language)
    {
        string prefix = $"ffx_ps2/ffx/master/new_{language.GameCode()}pc/";
        return archive.Entries.Where(entry =>
        {
            if (!entry.Path.StartsWith(prefix, StringComparison.Ordinal) || !entry.Path.EndsWith(".bin", StringComparison.Ordinal)) return false;
            string name = Path.GetFileNameWithoutExtension(entry.Path);
            return entry.Path == language.EventMessagesPath(name) || entry.Path == language.BattleMessagesPath(name);
        }).OrderBy(e => e.Path, StringComparer.Ordinal);
    }

    private static IEnumerable<IReadOnlyDictionary<string, object>> ReadMessages(MessageTable table, Charset charset)
    {
        for (int i = 0; i < table.Messages.Count; i++)
        {
            var message = table.Messages[i];
            var row = new Dictionary<string, object> { ["index"] = (long)i };
            if (message.Text is { } text) row.Add("text", charset.Decode(text));
            if (message.Flags != 0) row.Add("flags", (long)message.Flags);
            if (message.Alternate is { } alternate)
            {
                if (alternate.Text is { } alt) row.Add("alternate", charset.Decode(alt));
                row.Add("alternate_flags", (long)alternate.Flags);
            }
            yield return row;
        }
    }

    private static string Run(string executable, string[] args, string? stdin = null)
    {
        var info = new ProcessStartInfo(executable) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = stdin is not null };
        foreach (string arg in args) info.ArgumentList.Add(arg);
        info.Environment["FFX_NO_STEAM"] = "1";
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Failed to start oracle");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (stdin is not null) { process.StandardInput.Write(stdin); process.StandardInput.Close(); }
        if (!process.WaitForExit(30000)) { process.Kill(entireProcessTree: true); throw new TimeoutException("Oracle did not finish in 30 seconds"); }
        Assert.True(process.ExitCode == 0, $"{executable} {string.Join(' ', args)} exited {process.ExitCode}: {stderr.GetAwaiter().GetResult()}");
        return stdout.GetAwaiter().GetResult();
    }
}
