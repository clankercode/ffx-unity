// FFXU (lane C1, shadow-harness): what a checkpoint sees, and the extension point the C# game's later stages use.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Game.Atel.Text;
using FFXU.Game.Data;

namespace FFXU.Shadow
{
    /// <summary>
    /// One place where the C# code answers a question the native game also answers. The harness calls
    /// <see cref="Observe"/> once for every core update it sees (every update under <c>--shadow-lockstep</c>), with that
    /// update's snapshot; the checkpoint decides whether its trigger fired, compares what both sides have through
    /// <see cref="ShadowContext.Report"/>, and returns whether it compared anything (its cost is counted as active then,
    /// idle otherwise). A checkpoint only reads: it never changes the game because of a comparison.
    /// <para>
    /// C2 (the Atel VM) adds its own with <see cref="ShadowHarness.Register"/>: run the C# VM for the update, then compare
    /// its workers' state with the snapshot's. docs/shadow.md has the rules.
    /// </para>
    /// </summary>
    public interface IShadowCheckpoint
    {
        /// <summary>The name in the report and the log (<c>saveLoad</c>); fields are <c>name.path</c>.</summary>
        string Name { get; }

        /// <summary>Looks at one update. Returns whether it compared something (its cost counts as active).</summary>
        bool Observe(ShadowContext context);

        /// <summary>The run ends: report what never came as missing samples (a battle that never started).</summary>
        void Finish(ShadowContext context);
    }

    /// <summary>The native answers a checkpoint can ask for besides the snapshot (a seam: tests give fakes).</summary>
    public interface IShadowNative
    {
        /// <summary>B68's disassembly JSON (<c>ffxu_atel_disasm</c>): "" for the running script, <c>ctrl:N</c> from memory.</summary>
        string AtelDisasm(string which);
        /// <summary>The message window's text as FFXU draws it, for the held update only; null when it has none.</summary>
        string? MessageText(uint update, uint window, string language);
        /// <summary>The battle view ("FXBV") of the newest update; 0 without one.</summary>
        int BattleView(ref byte[] buffer);
        /// <summary>The battle cameras ("FXBC"; the battle file's name at bytes 56..67); 0 without them.</summary>
        int BattleCameras(byte[] buffer);
        /// <summary>Starts a battle (field index into the encounter table, group, formation); false when refused.</summary>
        bool RequestBattle(int field, int group, int formation);
        /// <summary>B68's live workers (<c>"ATLW"</c>, <c>ffxu_atel_workers</c>) as they are now; 0 without them.</summary>
        int AtelWorkers(ref byte[] buffer);
        /// <summary>C2's record of the game's Atel interpreter for the update that ended at the boundary whose snapshot
        /// counts <paramref name="update"/> (native/include/ffx_unity_atel.h); 0 when not kept, -1 without a record.</summary>
        int AtelShadowLog(uint update, ref byte[] buffer);
    }

    /// <summary>The C# side's inputs: archive files, read once each, and what is built from them.</summary>
    public sealed class ShadowSources
    {
        private readonly Func<string, byte[]> _read;
        private readonly Dictionary<GameLanguage, Charset> _charsets = new();
        private EncounterTable? _encounters;

        /// <param name="read">Reads an archive file by its path (<c>VbfArchive.Read</c>); throws when it is missing.</param>
        public ShadowSources(Func<string, byte[]> read) => _read = read;

        public byte[] Read(string path) => _read(path);

        public Charset Charset(GameLanguage language)
        {
            if (!_charsets.TryGetValue(language, out var c))
                _charsets[language] = c = new Charset(_read(language.CharsetPath()), language);
            return c;
        }

        public EncounterTable Encounters => _encounters ??= EncounterTable.Parse(_read(EncounterTable.ArchivePath));
    }

    /// <summary>What every checkpoint gets for one update.</summary>
    public sealed class ShadowContext
    {
        public ShadowContext(ShadowReport report, ShadowSources sources, IShadowNative? native)
        {
            Report = report;
            Sources = sources;
            Native = native;
        }

        public ShadowReport Report { get; }
        public ShadowSources Sources { get; }
        /// <summary>Null in tests that give none (a checkpoint that needs it reports a missing sample).</summary>
        public IShadowNative? Native { get; }
        /// <summary>The update's snapshot, as the game's state was at the end of <see cref="Snapshot.Update"/>.</summary>
        public Snapshot Snapshot { get; set; } = new();
        public uint Update => Snapshot.Update;

        /// <summary>The run's developer save (<c>--devsave=N</c>), 0 without one.</summary>
        public int DevSave { get; set; }
        /// <summary>The update held when the native side answered the developer save request, -1 before.</summary>
        public long RequestResultUpdate { get; set; } = -1;
        /// <summary>That answer (<c>developer save N map M entrance E scenario S ...</c>, or <c>err ...</c>).</summary>
        public string RequestResult { get; set; } = "";
        /// <summary>The battle the run asks for (<c>--battle=F,G,N</c>), or null.</summary>
        public (int Field, int Group, int Formation)? Battle { get; set; }
    }
}
