// FFXU (lane B433, frame-telemetry): per-frame Unity + native game-thread timing rings, statistics, CSV export,
// bug-report game-thread summary, zero-allocation main-thread probes, and live collector.
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Interop;
using FFXU.Runtime.Effects;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime
{
    /// <summary>Named parts of a display frame's main-thread time.</summary>
    public enum TelemetryPart
    {
        GameHost = 0,
        World = 1,
        Effects = 2,
        PoseCloth = 3,
        Cameras = 4,
        Ui = 5,
        Mods = 6,
        RenderRecord = 7,
        Other = 8,
        Waits = 9,
    }

    public static class TelemetryPartInfo
    {
        public const int WorkPartCount = 9;
        public const int PartCount = 10;

        public static readonly string[] Names =
        {
            "GameHost",
            "World (3D)",
            "Effects",
            "Pose & Cloth",
            "Cameras",
            "UI (Toolkit)",
            "Mods (Lua)",
            "Render Record",
            "Other Main",
            "Waits / Sleep",
        };

        public static readonly string[] ShortNames =
        {
            "Host", "World", "FX", "Pose", "Cam", "UI", "Mods", "Render", "Other", "Waits",
        };

        public static readonly Color32[] Colors =
        {
            new Color32(0x56, 0xb4, 0xe9, 0xff), // GameHost: sky blue
            new Color32(0x00, 0x9e, 0x73, 0xff), // World: emerald
            new Color32(0xe6, 0x9f, 0x00, 0xff), // Effects: amber
            new Color32(0xcc, 0x79, 0xa7, 0xff), // PoseCloth: orchid
            new Color32(0x7c, 0x8c, 0xff, 0xff), // Cameras: periwinkle
            new Color32(0xf0, 0xe4, 0x42, 0xff), // Ui: warm yellow
            new Color32(0xd5, 0x5e, 0x00, 0xff), // Mods: vermilion
            new Color32(0x4f, 0xc3, 0xc7, 0xff), // RenderRecord: cyan
            new Color32(0x8c, 0x96, 0xa4, 0xff), // Other: slate
            new Color32(0x4b, 0x55, 0x63, 0xff), // Waits: muted charcoal
        };
    }

    /// <summary>One display frame's main-thread breakdown, render thread, GPU, and gap (ms; negative = unavailable).</summary>
    public readonly struct DisplayFrameSample
    {
        public readonly double Time;
        public readonly int FrameNumber;
        public readonly float GapMs;
        public readonly float MainWorkMs;
        public readonly float RenderThreadMs;
        public readonly float GpuMs;
        public readonly float GameHostMs;
        public readonly float WorldMs;
        public readonly float EffectsMs;
        public readonly float PoseClothMs;
        public readonly float CamerasMs;
        public readonly float UiMs;
        public readonly float ModsMs;
        public readonly float RenderRecordMs;
        public readonly float OtherMs;
        public readonly float WaitsMs;
        public readonly long SnapshotUpdate;
        public readonly long SnapshotTick;
        public readonly float GameSpeed;
        public readonly bool NewSnapshot;
        public readonly float SnapshotWallGapMs;

        public DisplayFrameSample(
            double time,
            int frameNumber,
            float gapMs,
            float mainWorkMs,
            float renderThreadMs,
            float gpuMs,
            float gameHostMs,
            float worldMs,
            float effectsMs,
            float poseClothMs,
            float camerasMs,
            float uiMs,
            float modsMs,
            float renderRecordMs,
            float otherMs,
            float waitsMs,
            long snapshotUpdate = 0,
            long snapshotTick = 0,
            float gameSpeed = 1f,
            bool newSnapshot = false,
            float snapshotWallGapMs = 0f)
        {
            Time = time;
            FrameNumber = frameNumber;
            GapMs = gapMs;
            MainWorkMs = mainWorkMs;
            RenderThreadMs = renderThreadMs;
            GpuMs = gpuMs;
            GameHostMs = gameHostMs;
            WorldMs = worldMs;
            EffectsMs = effectsMs;
            PoseClothMs = poseClothMs;
            CamerasMs = camerasMs;
            UiMs = uiMs;
            ModsMs = modsMs;
            RenderRecordMs = renderRecordMs;
            OtherMs = otherMs;
            WaitsMs = waitsMs;
            SnapshotUpdate = snapshotUpdate;
            SnapshotTick = snapshotTick;
            GameSpeed = gameSpeed;
            NewSnapshot = newSnapshot;
            SnapshotWallGapMs = snapshotWallGapMs;
        }

        public float PartMs(TelemetryPart part) => part switch
        {
            TelemetryPart.GameHost => GameHostMs,
            TelemetryPart.World => WorldMs,
            TelemetryPart.Effects => EffectsMs,
            TelemetryPart.PoseCloth => PoseClothMs,
            TelemetryPart.Cameras => CamerasMs,
            TelemetryPart.Ui => UiMs,
            TelemetryPart.Mods => ModsMs,
            TelemetryPart.RenderRecord => RenderRecordMs,
            TelemetryPart.Other => OtherMs,
            TelemetryPart.Waits => WaitsMs,
            _ => 0f,
        };
    }

    /// <summary>One native game-thread update (<c>PApplication::frame</c>), in milliseconds.</summary>
    public readonly struct GameUpdateSample
    {
        public readonly ulong Seq;
        public readonly double Time;
        public readonly ulong WallNs;
        public readonly float FrameMs;
        public readonly float BoundaryMs;
        public readonly float UpdateMs;
        public readonly float GameRenderMs;
        public readonly float FlipMs;
        public readonly float SleepMs;
        public readonly int Ticks;
        public readonly float Speed;
        public readonly int SpeedUpYes;
        public readonly int SpeedUpNo;
        public readonly bool Paused;
        public readonly bool SpeedUpRefused;
        public readonly bool MissedDeadline;

        public GameUpdateSample(
            ulong seq,
            double time,
            ulong wallNs,
            float frameMs,
            float boundaryMs,
            float updateMs,
            float gameRenderMs,
            float flipMs,
            float sleepMs,
            int ticks,
            float speed,
            int speedUpYes,
            int speedUpNo,
            bool paused,
            bool speedUpRefused)
        {
            Seq = seq;
            Time = time;
            WallNs = wallNs;
            FrameMs = frameMs;
            BoundaryMs = boundaryMs;
            UpdateMs = updateMs;
            GameRenderMs = gameRenderMs;
            FlipMs = flipMs;
            SleepMs = sleepMs;
            Ticks = ticks;
            Speed = speed;
            SpeedUpYes = speedUpYes;
            SpeedUpNo = speedUpNo;
            Paused = paused;
            SpeedUpRefused = speedUpRefused;
            MissedDeadline = TelemetryMath.IsMissedDeadline(frameMs, speed, paused);
        }

        public static GameUpdateSample FromNative(in HostTelemetryRow row, double alignedTimeSeconds)
        {
            float frameMs = row.FrameNs * 1e-6f;
            float animateMs = row.AnimateNs * 1e-6f;
            float updateMs = row.UpdateNs * 1e-6f;
            float boundaryMs = Math.Max(0f, animateMs - updateMs);
            float renderMs = row.RenderNs * 1e-6f;
            float flipMs = row.FlipNs * 1e-6f;
            float sleepMs = row.SleepNs * 1e-6f;
            float speed = row.SpeedMilli * 0.001f;
            bool paused = (row.Flags & HostTelemetryRow.FlagPaused) != 0 || row.SpeedMilli == 0;
            bool refused = (row.Flags & HostTelemetryRow.FlagSpeedUpRefused) != 0 || row.SpeedUpNo > 0;
            return new GameUpdateSample(
                row.Seq, alignedTimeSeconds, row.WallNs,
                frameMs, boundaryMs, updateMs, renderMs, flipMs, sleepMs,
                (int)row.Ticks, speed, row.SpeedUpYes, row.SpeedUpNo, paused, refused);
        }
    }

    /// <summary>Summary statistics over a window (ms).</summary>
    public readonly struct TelemetryStats
    {
        public readonly int Samples;
        public readonly float Last;
        public readonly float Mean;
        public readonly float P50;
        public readonly float P95;
        public readonly float P99;
        public readonly float Max;

        public bool Available => Samples > 0;

        public TelemetryStats(int samples, float last, float mean, float p50, float p95, float p99, float max)
        {
            Samples = samples;
            Last = last;
            Mean = mean;
            P50 = p50;
            P95 = p95;
            P99 = p99;
            Max = max;
        }
    }

    /// <summary>Top-line verdict answering whether ×1 runs at 30 ticks/s and where the time goes.</summary>
    public readonly struct TelemetryVerdict
    {
        public readonly float TicksPerSecond;
        public readonly float ExpectedTicksPerSecond;
        public readonly float RunningSpeed;
        public readonly float GameThreadBusyPercent;
        public readonly float MissedDeadlinesPerSecond;
        public readonly float DisplayFps;
        public readonly float MainWorkMeanMs;
        public readonly float UpdatesPerSecond;
        public readonly float TicksPerUpdate;
        public readonly int SpeedUpYes;
        public readonly int SpeedUpNo;
        public readonly bool HasNativeGameData;

        public TelemetryVerdict(
            float ticksPerSecond,
            float expectedTicksPerSecond,
            float runningSpeed,
            float gameThreadBusyPercent,
            float missedDeadlinesPerSecond,
            float displayFps,
            float mainWorkMeanMs,
            float updatesPerSecond,
            float ticksPerUpdate,
            int speedUpYes,
            int speedUpNo,
            bool hasNativeGameData)
        {
            TicksPerSecond = ticksPerSecond;
            ExpectedTicksPerSecond = expectedTicksPerSecond;
            RunningSpeed = runningSpeed;
            GameThreadBusyPercent = gameThreadBusyPercent;
            MissedDeadlinesPerSecond = missedDeadlinesPerSecond;
            DisplayFps = displayFps;
            MainWorkMeanMs = mainWorkMeanMs;
            UpdatesPerSecond = updatesPerSecond;
            TicksPerUpdate = ticksPerUpdate;
            SpeedUpYes = speedUpYes;
            SpeedUpNo = speedUpNo;
            HasNativeGameData = hasNativeGameData;
        }

        public string FormatLine()
        {
            var sb = new StringBuilder(160);
            AppendLine(sb);
            return sb.ToString();
        }

        public void AppendLine(StringBuilder sb)
        {
            sb.Append("game ticks/s ")
              .Append(TicksPerSecond.ToString("F1", CultureInfo.InvariantCulture))
              .Append(" (expected ")
              .Append(ExpectedTicksPerSecond.ToString("F0", CultureInfo.InvariantCulture))
              .Append(" at ×")
              .Append(RunningSpeed.ToString("0.##", CultureInfo.InvariantCulture))
              .Append(")");
            if (HasNativeGameData)
            {
                sb.Append(" · game-thread busy ")
                  .Append(GameThreadBusyPercent.ToString("F0", CultureInfo.InvariantCulture))
                  .Append("% · missed deadlines ")
                  .Append(MissedDeadlinesPerSecond.ToString("F1", CultureInfo.InvariantCulture))
                  .Append("/s");
            }
            sb.Append(" · display ")
              .Append(DisplayFps.ToString("F0", CultureInfo.InvariantCulture))
              .Append(" fps · main work ")
              .Append(MainWorkMeanMs >= 0f ? MainWorkMeanMs.ToString("F2", CultureInfo.InvariantCulture) + " ms" : "unavailable");
        }
    }

    public readonly struct ModCsvRow
    {
        public readonly double Time;
        public readonly int FrameNumber;
        public readonly string ModId;
        public readonly float Ms;

        public ModCsvRow(double time, int frameNumber, string modId, float ms)
        {
            Time = time;
            FrameNumber = frameNumber;
            ModId = modId ?? "";
            Ms = ms;
        }
    }

    /// <summary>Fixed-capacity ring of display-frame telemetry samples (600 frames by default; zero-alloc).</summary>
    public sealed class DisplayFrameRing
    {
        public const int DefaultCapacity = 600;
        private readonly DisplayFrameSample[] _samples;
        private int _next, _count;

        public int Capacity => _samples.Length;
        public int Count => _count;

        public DisplayFrameRing(int capacity = DefaultCapacity)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _samples = new DisplayFrameSample[capacity];
        }

        public void Clear() { _next = 0; _count = 0; }

        public void Add(in DisplayFrameSample sample)
        {
            if (!double.IsFinite(sample.Time)) return;
            _samples[_next] = sample;
            _next++;
            if (_next == _samples.Length) _next = 0;
            if (_count < _samples.Length) _count++;
        }

        public DisplayFrameSample this[int i]
        {
            get
            {
                if ((uint)i >= (uint)_count) throw new ArgumentOutOfRangeException(nameof(i));
                int oldest = _count == _samples.Length ? _next : 0;
                return _samples[(oldest + i) % _samples.Length];
            }
        }

        public int CopyWindow(double nowSeconds, double windowSeconds, DisplayFrameSample[] destination)
        {
            if (destination == null || destination.Length == 0 || _count == 0
                || !double.IsFinite(nowSeconds) || !double.IsFinite(windowSeconds) || windowSeconds <= 0.0)
                return 0;
            int cap = _samples.Length;
            int oldest = _count == cap ? _next : 0;
            double cutoff = nowSeconds - windowSeconds;
            int start = _count;
            for (int i = 0; i < _count; i++)
            {
                if (_samples[(oldest + i) % cap].Time >= cutoff - 1e-6)
                {
                    start = i;
                    break;
                }
            }
            if (start >= _count) return 0;
            int avail = _count - start;
            if (avail > destination.Length) start += avail - destination.Length;
            int copied = 0;
            for (int i = start; i < _count; i++)
            {
                var s = _samples[(oldest + i) % cap];
                if (s.Time > nowSeconds + 1e-6) continue;
                destination[copied++] = s;
            }
            return copied;
        }
    }

    /// <summary>Fixed-capacity ring of native game-thread update samples (512 updates by default; zero-alloc).</summary>
    public sealed class GameUpdateRing
    {
        public const int DefaultCapacity = 512;
        private readonly GameUpdateSample[] _samples;
        private int _next, _count;

        public int Capacity => _samples.Length;
        public int Count => _count;

        public GameUpdateRing(int capacity = DefaultCapacity)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _samples = new GameUpdateSample[capacity];
        }

        public void Clear() { _next = 0; _count = 0; }

        public void Add(in GameUpdateSample sample)
        {
            if (!double.IsFinite(sample.Time)) return;
            _samples[_next] = sample;
            _next++;
            if (_next == _samples.Length) _next = 0;
            if (_count < _samples.Length) _count++;
        }

        public GameUpdateSample this[int i]
        {
            get
            {
                if ((uint)i >= (uint)_count) throw new ArgumentOutOfRangeException(nameof(i));
                int oldest = _count == _samples.Length ? _next : 0;
                return _samples[(oldest + i) % _samples.Length];
            }
        }

        public int CopyWindow(double nowSeconds, double windowSeconds, GameUpdateSample[] destination)
        {
            if (destination == null || destination.Length == 0 || _count == 0
                || !double.IsFinite(nowSeconds) || !double.IsFinite(windowSeconds) || windowSeconds <= 0.0)
                return 0;
            int cap = _samples.Length;
            int oldest = _count == cap ? _next : 0;
            double cutoff = nowSeconds - windowSeconds;
            int start = _count;
            for (int i = 0; i < _count; i++)
            {
                if (_samples[(oldest + i) % cap].Time >= cutoff - 1e-6)
                {
                    start = i;
                    break;
                }
            }
            if (start >= _count) return 0;
            int avail = _count - start;
            if (avail > destination.Length) start += avail - destination.Length;
            int copied = 0;
            for (int i = start; i < _count; i++)
            {
                var s = _samples[(oldest + i) % cap];
                if (s.Time > nowSeconds + 1e-6) continue;
                destination[copied++] = s;
            }
            return copied;
        }
    }

    /// <summary>Per-mod Lua timing ring (fixed 32-mod table, 600 frames each; zero allocations per frame).</summary>
    public sealed class ModTimingRing
    {
        public const int MaxMods = 32;
        public const int Capacity = DisplayFrameRing.DefaultCapacity;

        public readonly struct Entry
        {
            public readonly double Time;
            public readonly int FrameNumber;
            public readonly float Ms;
            public Entry(double time, int frameNumber, float ms) { Time = time; FrameNumber = frameNumber; Ms = ms; }
        }

        private sealed class Slot
        {
            internal string Id = "", Name = "";
            internal readonly Entry[] Entries = new Entry[Capacity];
            internal int Next, Count;
        }

        private readonly Slot[] _slots = new Slot[MaxMods];
        private int _modCount;

        public int ModCount => _modCount;

        public ModTimingRing()
        {
            for (int i = 0; i < MaxMods; i++) _slots[i] = new Slot();
        }

        public void Clear()
        {
            for (int i = 0; i < _modCount; i++) { _slots[i].Next = 0; _slots[i].Count = 0; }
            _modCount = 0;
        }

        public string ModId(int index) => (uint)index < (uint)_modCount ? _slots[index].Id : "";
        public string ModName(int index) => (uint)index < (uint)_modCount ? _slots[index].Name : "";

        public void Record(string id, string name, double time, int frameNumber, float ms)
        {
            if (string.IsNullOrEmpty(id) || !double.IsFinite(time) || !float.IsFinite(ms)) return;
            Slot? slot = null;
            for (int i = 0; i < _modCount; i++)
            {
                if (string.Equals(_slots[i].Id, id, StringComparison.Ordinal)) { slot = _slots[i]; break; }
            }
            if (slot == null)
            {
                if (_modCount >= MaxMods) return;
                slot = _slots[_modCount++];
                slot.Id = id;
                slot.Name = string.IsNullOrEmpty(name) ? id : name;
                slot.Next = 0;
                slot.Count = 0;
            }
            slot.Entries[slot.Next] = new Entry(time, frameNumber, Math.Max(0f, ms));
            slot.Next++;
            if (slot.Next == Capacity) slot.Next = 0;
            if (slot.Count < Capacity) slot.Count++;
        }

        public TelemetryStats ComputeStats(int index, double nowSeconds, double windowSeconds, float[] scratch)
        {
            if ((uint)index >= (uint)_modCount || scratch == null || scratch.Length == 0) return default;
            var slot = _slots[index];
            if (slot.Count == 0) return default;
            int oldest = slot.Count == Capacity ? slot.Next : 0;
            double cutoff = nowSeconds - windowSeconds;
            int n = 0;
            float last = 0f;
            for (int i = 0; i < slot.Count && n < scratch.Length; i++)
            {
                var e = slot.Entries[(oldest + i) % Capacity];
                if (e.Time < cutoff - 1e-6 || e.Time > nowSeconds + 1e-6) continue;
                scratch[n++] = e.Ms;
                last = e.Ms;
            }
            return TelemetryMath.ComputeStats(scratch, n, last);
        }

        public int CopyAllForCsv(double nowSeconds, double windowSeconds, ModCsvRow[] destination)
        {
            if (destination == null || destination.Length == 0) return 0;
            int written = 0;
            double cutoff = nowSeconds - windowSeconds;
            for (int m = 0; m < _modCount && written < destination.Length; m++)
            {
                var slot = _slots[m];
                if (slot.Count == 0) continue;
                int oldest = slot.Count == Capacity ? slot.Next : 0;
                for (int i = 0; i < slot.Count && written < destination.Length; i++)
                {
                    var e = slot.Entries[(oldest + i) % Capacity];
                    if (e.Time < cutoff - 1e-6 || e.Time > nowSeconds + 1e-6) continue;
                    destination[written++] = new ModCsvRow(e.Time, e.FrameNumber, slot.Id, e.Ms);
                }
            }
            return written;
        }
    }

    /// <summary>Deadlines, percentiles, and verdict calculations (zero-allocation float sort via <see cref="FloatSort"/>).</summary>
    public static class TelemetryMath
    {
        public const float BaseTicksPerSecond = 30f;

        /// <summary>Target period per game tick at <paramref name="speed"/> (33.33 ms at ×1, 16.67 at ×2, 8.33 at ×4).</summary>
        public static float DeadlineMs(float speed) =>
            float.IsFinite(speed) && speed > 0.01f ? 1000f / (BaseTicksPerSecond * speed) : 0f;

        /// <summary>True when an unpaused game update exceeded its tick deadline at the running speed.</summary>
        public static bool IsMissedDeadline(float frameMs, float speed, bool paused) =>
            !paused && float.IsFinite(frameMs) && speed > 0.01f && frameMs > DeadlineMs(speed);

        /// <summary>Computes mean and p50/p95/p99/max in place over <paramref name="scratch"/>[0..<paramref name="count"/>].</summary>
        public static TelemetryStats ComputeStats(float[] scratch, int count, float last)
        {
            if (scratch == null || count <= 0) return default;
            if (count > scratch.Length) count = scratch.Length;
            double sum = 0.0;
            for (int i = 0; i < count; i++) sum += scratch[i];
            FloatSort.Sort(scratch, count);
            float mean = (float)(sum / count);
            float p50 = Percentile(scratch, count, 0.50);
            float p95 = Percentile(scratch, count, 0.95);
            float p99 = Percentile(scratch, count, 0.99);
            float max = scratch[count - 1];
            return new TelemetryStats(count, last, mean, p50, p95, p99, max);
        }

        private static float Percentile(float[] sorted, int n, double rank)
        {
            int idx = (int)Math.Ceiling(rank * n) - 1;
            if (idx < 0) idx = 0;
            else if (idx >= n) idx = n - 1;
            return sorted[idx];
        }

        public static TelemetryVerdict SummarizeVerdict(
            float tickMeterRate,
            float runningSpeed,
            DisplayFrameSample[] display,
            int displayCount,
            GameUpdateSample[] game,
            int gameCount)
        {
            float expected = TickMath.ExpectedRate(runningSpeed);
            double gapSum = 0.0, workSum = 0.0;
            int gapN = 0, workN = 0;
            for (int i = 0; i < displayCount; i++)
            {
                var d = display[i];
                if (d.GapMs > 0f && float.IsFinite(d.GapMs)) { gapSum += d.GapMs; gapN++; }
                if (d.MainWorkMs >= 0f && float.IsFinite(d.MainWorkMs)) { workSum += d.MainWorkMs; workN++; }
            }
            float displayFps = gapN > 0 && gapSum > 0.0 ? (float)(1000.0 / (gapSum / gapN)) : 0f;
            float mainWorkMean = workN > 0 ? (float)(workSum / workN) : -1f;

            bool hasGame = gameCount > 0;
            float busyPct = 0f, missedPerSec = 0f, updatesPerSec = 0f, ticksPerUpdate = 0f;
            int yes = 0, no = 0;
            float ticksRate = tickMeterRate;
            if (hasGame)
            {
                double frameSum = 0.0, sleepSum = 0.0;
                int missed = 0, ticksSum = 0;
                for (int i = 0; i < gameCount; i++)
                {
                    var g = game[i];
                    frameSum += g.FrameMs;
                    sleepSum += g.SleepMs;
                    ticksSum += g.Ticks;
                    yes += g.SpeedUpYes;
                    no += g.SpeedUpNo;
                    if (g.MissedDeadline) missed++;
                }
                double totalLoopMs = frameSum + sleepSum;
                busyPct = totalLoopMs > 0.0 ? Mathf.Clamp((float)(100.0 * frameSum / totalLoopMs), 0f, 100f) : 0f;
                double spanS = gameCount > 1
                    ? Math.Max(0.001, game[gameCount - 1].Time - game[0].Time)
                    : Math.Max(0.001, totalLoopMs * 1e-3);
                // Span of N updates includes the first update's own duration when computing per-second rates.
                double rateSpanS = gameCount > 1
                    ? Math.Max(0.001, (game[gameCount - 1].Time - game[0].Time) + (game[0].FrameMs + game[0].SleepMs) * 1e-3)
                    : spanS;
                missedPerSec = (float)(missed / rateSpanS);
                updatesPerSec = (float)(gameCount / rateSpanS);
                ticksPerUpdate = (float)ticksSum / gameCount;
                if (ticksRate <= 0f && ticksSum > 0)
                    ticksRate = (float)(ticksSum / rateSpanS);
            }

            return new TelemetryVerdict(
                ticksRate, expected, runningSpeed, busyPct, missedPerSec,
                displayFps, mainWorkMean, updatesPerSec, ticksPerUpdate, yes, no, hasGame);
        }
    }

    /// <summary>RFC-4180 CSV exporter for display-frame, game-update, and per-mod rings.</summary>
    public static class TelemetryCsv
    {
        public const string Header =
            "kind,time_s,seq_or_frame,gap_ms,main_work_ms,render_thread_ms,gpu_ms," +
            "game_host_ms,world_ms,effects_ms,pose_cloth_ms,cameras_ms,ui_ms,mods_ms,render_record_ms,other_ms,waits_ms," +
            "game_frame_ms,game_boundary_ms,game_update_ms,game_render_ms,game_flip_ms,game_sleep_ms," +
            "game_ticks,game_speed,speed_up_yes,speed_up_no,missed_deadline,mod_id,mod_ms";

        public static int Write(
            TextWriter writer,
            DisplayFrameSample[] display,
            int displayCount,
            GameUpdateSample[] game,
            int gameCount,
            ModCsvRow[]? mods = null,
            int modCount = 0)
        {
            if (writer == null) throw new ArgumentNullException(nameof(writer));
            writer.WriteLine(Header);
            int rows = 0;
            var ci = CultureInfo.InvariantCulture;
            for (int i = 0; i < displayCount; i++)
            {
                var d = display[i];
                writer.Write("display,");
                writer.Write(d.Time.ToString("F4", ci)); writer.Write(',');
                writer.Write(d.FrameNumber.ToString(ci)); writer.Write(',');
                WriteMs(writer, d.GapMs, ci); writer.Write(',');
                WriteOptMs(writer, d.MainWorkMs, ci); writer.Write(',');
                WriteOptMs(writer, d.RenderThreadMs, ci); writer.Write(',');
                WriteOptMs(writer, d.GpuMs, ci); writer.Write(',');
                WriteMs(writer, d.GameHostMs, ci); writer.Write(',');
                WriteMs(writer, d.WorldMs, ci); writer.Write(',');
                WriteMs(writer, d.EffectsMs, ci); writer.Write(',');
                WriteMs(writer, d.PoseClothMs, ci); writer.Write(',');
                WriteMs(writer, d.CamerasMs, ci); writer.Write(',');
                WriteMs(writer, d.UiMs, ci); writer.Write(',');
                WriteMs(writer, d.ModsMs, ci); writer.Write(',');
                WriteMs(writer, d.RenderRecordMs, ci); writer.Write(',');
                WriteMs(writer, d.OtherMs, ci); writer.Write(',');
                WriteMs(writer, d.WaitsMs, ci);
                // 13 trailing empty columns for game + mod fields
                writer.WriteLine(",,,,,,,,,,,,,");
                rows++;
            }
            for (int i = 0; i < gameCount; i++)
            {
                var g = game[i];
                writer.Write("game,");
                writer.Write(g.Time.ToString("F4", ci)); writer.Write(',');
                writer.Write(g.Seq.ToString(ci));
                // 14 empty display columns
                writer.Write(",,,,,,,,,,,,,,,");
                WriteMs(writer, g.FrameMs, ci); writer.Write(',');
                WriteMs(writer, g.BoundaryMs, ci); writer.Write(',');
                WriteMs(writer, g.UpdateMs, ci); writer.Write(',');
                WriteMs(writer, g.GameRenderMs, ci); writer.Write(',');
                WriteMs(writer, g.FlipMs, ci); writer.Write(',');
                WriteMs(writer, g.SleepMs, ci); writer.Write(',');
                writer.Write(g.Ticks.ToString(ci)); writer.Write(',');
                writer.Write(g.Speed.ToString("0.###", ci)); writer.Write(',');
                writer.Write(g.SpeedUpYes.ToString(ci)); writer.Write(',');
                writer.Write(g.SpeedUpNo.ToString(ci)); writer.Write(',');
                writer.Write(g.MissedDeadline ? "1" : "0");
                writer.WriteLine(",,");
                rows++;
            }
            if (mods != null)
            {
                for (int i = 0; i < modCount; i++)
                {
                    var m = mods[i];
                    writer.Write("mod,");
                    writer.Write(m.Time.ToString("F4", ci)); writer.Write(',');
                    writer.Write(m.FrameNumber.ToString(ci));
                    // 25 empty display + game columns
                    writer.Write(",,,,,,,,,,,,,,,,,,,,,,,,,,");
                    WriteCsvField(writer, m.ModId); writer.Write(',');
                    writer.WriteLine(m.Ms.ToString("F3", ci));
                    rows++;
                }
            }
            return rows;
        }

        /// <summary>
        /// Resolves a CSV output path safely: rejects control characters, forbids relative <c>..</c> traversal outside
        /// <paramref name="baseDir"/>, and forbids rooted paths unless <paramref name="allowAbsolute"/> is true (CLI only).
        /// </summary>
        internal static bool TryResolveCsvPath(string? rawPath, string baseDir, bool allowAbsolute, out string resolved)
        {
            resolved = "";
            if (string.IsNullOrWhiteSpace(rawPath) || string.IsNullOrWhiteSpace(baseDir)) return false;
            for (int i = 0; i < rawPath.Length; i++)
                if (rawPath[i] < 0x20) return false;
            try
            {
                if (Path.IsPathRooted(rawPath))
                {
                    if (!allowAbsolute) return false;
                    resolved = Path.GetFullPath(rawPath);
                    return true;
                }
                string fullBase = Path.GetFullPath(baseDir);
                string full = Path.GetFullPath(Path.Combine(fullBase, rawPath));
                if (!IsPathInside(full, fullBase)) return false;
                resolved = full;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool IsPathInside(string path, string folder)
        {
            var cmp = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            string p = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string f = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return p.StartsWith(f, cmp);
        }

        public static int WriteFile(
            string path,
            DisplayFrameSample[] display,
            int displayCount,
            GameUpdateSample[] game,
            int gameCount,
            ModCsvRow[]? mods = null,
            int modCount = 0)
        {
            string full = Path.GetFullPath(path);
            string? dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using var writer = new StreamWriter(full, false, new UTF8Encoding(false));
            return Write(writer, display, displayCount, game, gameCount, mods, modCount);
        }

        private static void WriteMs(TextWriter w, float v, CultureInfo ci) =>
            w.Write(float.IsFinite(v) ? v.ToString("F3", ci) : "");

        private static void WriteOptMs(TextWriter w, float v, CultureInfo ci)
        {
            if (float.IsFinite(v) && v >= 0f) w.Write(v.ToString("F3", ci));
        }

        private static void WriteCsvField(TextWriter w, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            if (value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0) { w.Write(value); return; }
            w.Write('"');
            w.Write(value.Replace("\"", "\"\""));
            w.Write('"');
        }
    }

    /// <summary>Frozen game-thread timing summary for bug reports (<c>report.md</c> and <c>snapshot.txt</c>).</summary>
    internal sealed class GameThreadSnapshot
    {
        internal readonly double SpanSeconds;
        internal readonly float RunningSpeed;
        internal readonly float TicksPerSecond;
        internal readonly float ExpectedTicksPerSecond;
        internal readonly bool HasDetailedBreakdown;
        internal readonly int Updates;
        internal readonly float UpdatesPerSecond;
        internal readonly float TicksPerUpdate;
        internal readonly float BusyPercent;
        internal readonly int MissedDeadlines;
        internal readonly float MissedDeadlinesPerSecond;
        internal readonly int SpeedUpYes;
        internal readonly int SpeedUpNo;
        internal readonly TelemetryStats Frame;
        internal readonly TelemetryStats Update;
        internal readonly TelemetryStats GameRender;
        internal readonly TelemetryStats Boundary;
        internal readonly TelemetryStats Flip;
        internal readonly TelemetryStats Sleep;

        internal GameThreadSnapshot(
            double spanSeconds,
            float runningSpeed,
            float ticksPerSecond,
            float expectedTicksPerSecond,
            bool hasDetailedBreakdown,
            int updates,
            float updatesPerSecond,
            float ticksPerUpdate,
            float busyPercent,
            int missedDeadlines,
            float missedDeadlinesPerSecond,
            int speedUpYes,
            int speedUpNo,
            TelemetryStats frame,
            TelemetryStats update,
            TelemetryStats gameRender,
            TelemetryStats boundary,
            TelemetryStats flip,
            TelemetryStats sleep)
        {
            SpanSeconds = spanSeconds;
            RunningSpeed = runningSpeed;
            TicksPerSecond = ticksPerSecond;
            ExpectedTicksPerSecond = expectedTicksPerSecond;
            HasDetailedBreakdown = hasDetailedBreakdown;
            Updates = updates;
            UpdatesPerSecond = updatesPerSecond;
            TicksPerUpdate = ticksPerUpdate;
            BusyPercent = busyPercent;
            MissedDeadlines = missedDeadlines;
            MissedDeadlinesPerSecond = missedDeadlinesPerSecond;
            SpeedUpYes = speedUpYes;
            SpeedUpNo = speedUpNo;
            Frame = frame;
            Update = update;
            GameRender = gameRender;
            Boundary = boundary;
            Flip = flip;
            Sleep = sleep;
        }

        internal static GameThreadSnapshot FromWindow(
            double spanSeconds,
            float tickMeterRate,
            float runningSpeed,
            GameUpdateSample[] updates,
            int count)
        {
            float expected = TickMath.ExpectedRate(runningSpeed);
            if (updates == null || count <= 0)
            {
                return new GameThreadSnapshot(
                    spanSeconds, runningSpeed, tickMeterRate, expected,
                    false, 0, 0f, 0f, 0f, 0, 0f, 0, 0,
                    default, default, default, default, default, default);
            }
            var scratch = new float[count];
            double frameSum = 0.0, sleepSum = 0.0;
            int ticksSum = 0, missed = 0, yes = 0, no = 0;
            for (int i = 0; i < count; i++)
            {
                var u = updates[i];
                frameSum += u.FrameMs;
                sleepSum += u.SleepMs;
                ticksSum += u.Ticks;
                if (u.MissedDeadline) missed++;
                yes += u.SpeedUpYes;
                no += u.SpeedUpNo;
            }
            double totalLoopMs = frameSum + sleepSum;
            double rateSpan = count > 1
                ? Math.Max(0.001, (updates[count - 1].Time - updates[0].Time) + (updates[0].FrameMs + updates[0].SleepMs) * 1e-3)
                : Math.Max(0.001, spanSeconds > 0 ? spanSeconds : totalLoopMs * 1e-3);
            float busy = totalLoopMs > 0.0 ? Mathf.Clamp((float)(100.0 * frameSum / totalLoopMs), 0f, 100f) : 0f;
            float ups = (float)(count / rateSpan);
            float tpu = (float)ticksSum / count;
            float tps = tickMeterRate > 0f ? tickMeterRate : (float)(ticksSum / rateSpan);
            float mps = (float)(missed / rateSpan);

            TelemetryStats ComputeField(Func<GameUpdateSample, float> pick)
            {
                for (int i = 0; i < count; i++) scratch[i] = pick(updates[i]);
                return TelemetryMath.ComputeStats(scratch, count, pick(updates[count - 1]));
            }

            return new GameThreadSnapshot(
                rateSpan, runningSpeed, tps, expected, true, count, ups, tpu, busy,
                missed, mps, yes, no,
                ComputeField(u => u.FrameMs),
                ComputeField(u => u.UpdateMs),
                ComputeField(u => u.GameRenderMs),
                ComputeField(u => u.BoundaryMs),
                ComputeField(u => u.FlipMs),
                ComputeField(u => u.SleepMs));
        }

        internal void AppendMarkdown(StringBuilder b)
        {
            var ci = CultureInfo.InvariantCulture;
            if (!HasDetailedBreakdown && TicksPerSecond <= 0f)
            {
                b.Append("- Pace: not sampled (expected ")
                 .Append(ExpectedTicksPerSecond.ToString("F0", ci))
                 .Append(" at ×")
                 .Append(RunningSpeed.ToString("0.##", ci))
                 .Append(")\n");
                b.Append("- Detailed game-thread breakdown: inactive (open Frame telemetry with Shift+F9 or pass --telemetry)\n");
                return;
            }
            b.Append("- Pace: ")
             .Append(TicksPerSecond.ToString("F1", ci))
             .Append(" ticks/s (expected ")
             .Append(ExpectedTicksPerSecond.ToString("F0", ci))
             .Append(" at ×")
             .Append(RunningSpeed.ToString("0.##", ci))
             .Append(')');
            if (HasDetailedBreakdown)
            {
                b.Append(", ")
                 .Append(UpdatesPerSecond.ToString("F1", ci))
                 .Append(" updates/s (")
                 .Append(TicksPerUpdate.ToString("F2", ci))
                 .Append(" ticks/update), busy ")
                 .Append(BusyPercent.ToString("F0", ci))
                 .Append('%');
            }
            b.Append('\n');
            if (!HasDetailedBreakdown)
            {
                b.Append("- Detailed game-thread breakdown: inactive (open Frame telemetry with Shift+F9 or pass --telemetry)\n");
                return;
            }
            AppendRow(b, "Game frame", Frame, ci);
            AppendRow(b, "updateFFX", Update, ci);
            AppendRow(b, "Game render", GameRender, ci);
            AppendRow(b, "Boundary / observers", Boundary, ci);
            AppendRow(b, "Flip", Flip, ci);
            AppendRow(b, "Sleep / outside", Sleep, ci);
            b.Append("- Missed deadlines: ")
             .Append(MissedDeadlines.ToString(ci))
             .Append(" (")
             .Append(MissedDeadlinesPerSecond.ToString("F1", ci))
             .Append("/s), Sg_CanSpeedUp yes/no ")
             .Append(SpeedUpYes.ToString(ci))
             .Append('/')
             .Append(SpeedUpNo.ToString(ci))
             .Append('\n');
        }

        internal void WriteSnapshotSection(TextWriter writer)
        {
            var ci = CultureInfo.InvariantCulture;
            writer.WriteLine("== GameThread ==");
            if (!HasDetailedBreakdown && TicksPerSecond <= 0f)
            {
                writer.WriteLine(string.Format(ci, "Pace: not sampled (expected {0:F0} at x{1:0.##})",
                    ExpectedTicksPerSecond, RunningSpeed));
                writer.WriteLine("Breakdown: inactive");
                return;
            }
            writer.WriteLine(string.Format(ci, "Pace: {0:F1} ticks/s (expected {1:F0} at x{2:0.##})",
                TicksPerSecond, ExpectedTicksPerSecond, RunningSpeed));
            if (!HasDetailedBreakdown)
            {
                writer.WriteLine("Breakdown: inactive");
                return;
            }
            writer.WriteLine(string.Format(ci, "Window: {0:F2} s ({1} updates, {2:F1} updates/s, {3:F2} ticks/update, busy {4:F0}%)",
                SpanSeconds, Updates, UpdatesPerSecond, TicksPerUpdate, BusyPercent));
            WriteLineStats(writer, "GameFrame", Frame, ci);
            WriteLineStats(writer, "UpdateFFX", Update, ci);
            WriteLineStats(writer, "GameRender", GameRender, ci);
            WriteLineStats(writer, "Boundary", Boundary, ci);
            WriteLineStats(writer, "Flip", Flip, ci);
            WriteLineStats(writer, "Sleep", Sleep, ci);
            writer.WriteLine(string.Format(ci, "MissedDeadlines: {0} ({1:F1}/s), Sg_CanSpeedUp: {2}/{3}",
                MissedDeadlines, MissedDeadlinesPerSecond, SpeedUpYes, SpeedUpNo));
        }

        private static void AppendRow(StringBuilder b, string label, in TelemetryStats s, CultureInfo ci)
        {
            b.Append("- ").Append(label).Append(": mean ")
             .Append(s.Mean.ToString("F2", ci)).Append(" ms, p95 ")
             .Append(s.P95.ToString("F2", ci)).Append(" ms, p99 ")
             .Append(s.P99.ToString("F2", ci)).Append(" ms, max ")
             .Append(s.Max.ToString("F2", ci)).Append(" ms\n");
        }

        private static void WriteLineStats(TextWriter w, string label, in TelemetryStats s, CultureInfo ci) =>
            w.WriteLine(string.Format(ci, "{0}: mean {1:F2} ms, p50 {2:F2} ms, p95 {3:F2} ms, p99 {4:F2} ms, max {5:F2} ms",
                label, s.Mean, s.P50, s.P95, s.P99, s.Max));
    }

    /// <summary>
    /// Zero-allocation main-thread span accumulator for <see cref="FrameTelemetryCollector"/>.
    /// When <see cref="Active"/> is false, every call returns immediately in one branch with 0 B allocated.
    /// </summary>
    public static class TelemetryProbe
    {
        public static bool Active;

        private static readonly long[] PartTicks = new long[TelemetryPartInfo.PartCount];
        private static readonly string[] ModIds = new string[ModTimingRing.MaxMods];
        private static readonly string[] ModNames = new string[ModTimingRing.MaxMods];
        private static readonly long[] ModTicks = new long[ModTimingRing.MaxMods];
        private static int _modCount;

        public static long Begin() => Active ? Stopwatch.GetTimestamp() : 0L;

        public static void End(TelemetryPart part, long start)
        {
            if (!Active || start == 0L) return;
            long dt = Stopwatch.GetTimestamp() - start;
            if (dt > 0L) PartTicks[(int)part] += dt;
        }

        public static void AddTicks(TelemetryPart part, long ticks)
        {
            if (!Active || ticks <= 0L) return;
            PartTicks[(int)part] += ticks;
        }

        public static void SubtractTicks(TelemetryPart part, long ticks)
        {
            if (!Active || ticks <= 0L) return;
            long v = PartTicks[(int)part] - ticks;
            PartTicks[(int)part] = v > 0L ? v : 0L;
        }

        public static void ReportMod(string id, string name, long ticks)
        {
            if (!Active || string.IsNullOrEmpty(id)) return;
            for (int i = 0; i < _modCount; i++)
            {
                if (string.Equals(ModIds[i], id, StringComparison.Ordinal))
                {
                    if (ticks > 0L) ModTicks[i] += ticks;
                    return;
                }
            }
            if (_modCount < ModTimingRing.MaxMods)
            {
                int idx = _modCount++;
                ModIds[idx] = id;
                ModNames[idx] = string.IsNullOrEmpty(name) ? id : name;
                ModTicks[idx] = ticks > 0L ? ticks : 0L;
            }
        }

        internal static float ReadPartMs(TelemetryPart part) =>
            (float)(PartTicks[(int)part] * 1000.0 / Stopwatch.Frequency);

        internal static int ModCount => _modCount;
        internal static string GetModId(int i) => ModIds[i];
        internal static string GetModName(int i) => ModNames[i];
        internal static float GetModMs(int i) => (float)(ModTicks[i] * 1000.0 / Stopwatch.Frequency);

        public static void ResetFrame()
        {
            Array.Clear(PartTicks, 0, PartTicks.Length);
            Array.Clear(ModTicks, 0, _modCount);
            _modCount = 0;
        }
    }

    /// <summary>Marker type for PlayerLoop brackets spliced by <see cref="FrameTelemetryCollector"/>.</summary>
    internal struct FrameTelemetryLoop { }

    /// <summary>
    /// Lane B433 (frame-telemetry): collects per-display-frame Unity timings, per-mod Lua timings, and native
    /// per-game-update timings while active. Off by default: zero native recording, zero PlayerLoop hooks,
    /// zero ProfilerRecorders, and 0 B/frame when inactive.
    /// </summary>
    [DefaultExecutionOrder(200)] // after GameHost, StateView3D, CameraModes, Ui, EffectsRuntime, ModRuntime
    public sealed class FrameTelemetryCollector : MonoBehaviour
    {
        public static FrameTelemetryCollector? Instance { get; private set; }

        /// <summary>Lane B567: whether the collector is reading the probe's parts each frame (the bug report's cost line then
        /// leaves the probe to it, as its resets would cut the collector's frames in two).</summary>
        internal static bool Collecting => Instance != null && Instance._active;

        public readonly DisplayFrameRing DisplayRing = new DisplayFrameRing(DisplayFrameRing.DefaultCapacity);
        public readonly GameUpdateRing GameRing = new GameUpdateRing(GameUpdateRing.DefaultCapacity);
        public readonly ModTimingRing ModRing = new ModTimingRing();
        public readonly TickMeter Ticks = new TickMeter();

        private readonly HashSet<object> _owners = new HashSet<object>();
        private readonly HostTelemetryRow[] _nativeBuf = new HostTelemetryRow[GameUpdateRing.DefaultCapacity];
        private ulong _lastNativeSeq;
        private double _nativeTimeOffset;
        private bool _hasNativeOffset;
        private long _lastSnapshotUpdate = -1;
        private double _lastSnapshotWallTime;
        private bool _wasPaused;
        private bool _active;
        private bool _nativeEnabled;
        private bool _loopHooked;
        private bool _recordersOpen;
        private bool _skipNextFrame;
        private ProfilerRecorder _main, _presentWait, _present, _fps, _render, _gpu;

        // PlayerLoop brackets for UI Toolkit and Render Pipeline main-thread recording (zero alloc).
        private static long _uiPanelStart, _uiPanelTicks, _renderStart, _renderTicks;
        private static readonly PlayerLoopSystem.UpdateFunction UiBeginDelegate = OnUiBegin;
        private static readonly PlayerLoopSystem.UpdateFunction UiEndDelegate = OnUiEnd;
        private static readonly PlayerLoopSystem.UpdateFunction RenderBeginDelegate = OnRenderBegin;
        private static readonly PlayerLoopSystem.UpdateFunction RenderEndDelegate = OnRenderEnd;

        private string? _csvPath;
        private readonly object _csvOwner = new object();
        private bool _csvWritten;

        public bool IsActive => _active;
        public string? CsvPath => _csvPath;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            Ensure();
        }

        internal static FrameTelemetryCollector? Ensure()
        {
            if (Instance != null) return Instance;
            if (GameHost.Instance is not { } host || GameSettings.Flag("no-game")) return null;
            var existing = host.GetComponent<FrameTelemetryCollector>();
            return existing != null ? existing : host.gameObject.AddComponent<FrameTelemetryCollector>();
        }

        private void Awake()
        {
            Instance = this;
            _csvPath = GameSettings.Arg("telemetry-csv");
            if (!string.IsNullOrWhiteSpace(_csvPath))
                Acquire(_csvOwner);
        }

        public void Acquire(object owner)
        {
            if (owner == null) return;
            if (_owners.Add(owner) && !_active) SetActive(true);
        }

        public void Release(object owner)
        {
            if (owner == null) return;
            if (_owners.Remove(owner) && _owners.Count == 0 && _active) SetActive(false);
        }

        private void SetActive(bool on)
        {
            if (_active == on) return;
            _active = on;
            TelemetryProbe.Active = on;
            TelemetryProbe.ResetFrame();
            _uiPanelTicks = 0;
            _renderTicks = 0;
            if (on)
            {
                _skipNextFrame = true;
                _hasNativeOffset = false;
                // Keep _lastNativeSeq monotonic across close/reopen (and advance past any pre-existing rows)
                // so stale updates from an earlier session/room are never replayed as current.
                if (GameHost.Instance?.Game is { } game)
                {
                    int skipped = game.ReadTelemetry(_nativeBuf, _lastNativeSeq);
                    if (skipped > 0) _lastNativeSeq = _nativeBuf[skipped - 1].Seq;
                }
                Ticks.Reset();
                OpenRecorders();
                InstallLoopHooks();
                SyncNativeToggle(true);
            }
            else
            {
                SyncNativeToggle(false);
                RemoveLoopHooks();
                CloseRecorders();
            }
        }

        private void SyncNativeToggle(bool want)
        {
            var game = GameHost.Instance?.Game;
            if (game == null) { _nativeEnabled = false; return; }
            if (want == _nativeEnabled) return;
            if (game.SetTelemetryEnabled(want)) _nativeEnabled = want;
        }

        private void LateUpdate()
        {
            if (!_active) return;
            var host = GameHost.Instance;
            if (host == null || !host.Started || host.Game is not { } game) return;
            if (!_nativeEnabled) SyncNativeToggle(true);

            // Skip throttled/minimized frames and the first frame after activation (stale profiler counters).
            if (BackgroundPower.State == WindowState.Hidden || !OnDemandRendering.willCurrentFrameRender)
            {
                _skipNextFrame = true;
                TelemetryProbe.ResetFrame();
                _uiPanelTicks = 0;
                _renderTicks = 0;
                return;
            }
            double now = Time.realtimeSinceStartupAsDouble;
            float runningSpeed = (float)game.RunningSpeed;
            bool paused = game.IsPaused;
            FpsHud.Feed(Ticks, game.SnapshotTick, now, paused, TickMath.ExpectedRate(runningSpeed), ref _wasPaused);

            DrainNativeRows(game, now);

            if (_skipNextFrame)
            {
                _skipNextFrame = false;
                TelemetryProbe.ResetFrame();
                _uiPanelTicks = 0;
                _renderTicks = 0;
                return;
            }

            float gapMs = Time.unscaledDeltaTime * 1000f;
            double presentWait = Math.Max(Ms(_presentWait), Ms(_present));
            double targetFpsWait = Ms(_fps);
            float waitsMs = (float)(presentWait + targetFpsWait);
            float mainWorkMs = -1f;
            if (_main.Valid && _main.LastValue > 0)
                mainWorkMs = (float)Math.Max(0.0, _main.LastValue * 1e-6 - waitsMs);
            float renderThreadMs = _render.Valid && _render.LastValue > 0 ? (float)(_render.LastValue * 1e-6) : -1f;
            float gpuMs = _gpu.Valid && _gpu.LastValue > 0 ? (float)(_gpu.LastValue * 1e-6) : -1f;

            // PlayerLoop brackets capture the previous frame's UI Toolkit update+layout and URP FinishFrameRendering.
            float uiToolkitMs = (float)(_uiPanelTicks * 1000.0 / Stopwatch.Frequency);
            float renderRecRawMs = (float)(_renderTicks * 1000.0 / Stopwatch.Frequency);
            float renderRecMs = (float)Math.Max(0.0, renderRecRawMs - presentWait);
            _uiPanelTicks = 0;
            _renderTicks = 0;

            float gameHostMs = TelemetryProbe.ReadPartMs(TelemetryPart.GameHost);
            float worldMs = TelemetryProbe.ReadPartMs(TelemetryPart.World);
            float effectsMs = TelemetryProbe.ReadPartMs(TelemetryPart.Effects);
            float poseClothMs = TelemetryProbe.ReadPartMs(TelemetryPart.PoseCloth);
            float camerasMs = TelemetryProbe.ReadPartMs(TelemetryPart.Cameras);
            float uiMs = TelemetryProbe.ReadPartMs(TelemetryPart.Ui) + uiToolkitMs;
            float modsMs = TelemetryProbe.ReadPartMs(TelemetryPart.Mods);

            float namedSum = gameHostMs + worldMs + effectsMs + poseClothMs + camerasMs + uiMs + modsMs + renderRecMs;
            float otherMs = mainWorkMs >= 0f ? Math.Max(0f, mainWorkMs - namedSum) : 0f;
            if (mainWorkMs < 0f) mainWorkMs = namedSum;

            long snapUpdate = host.View.Current?.Update ?? 0L;
            long snapTick = game.SnapshotTick;
            bool newSnap = snapUpdate != _lastSnapshotUpdate && snapUpdate > 0;
            float snapWallGapMs = 0f;
            if (newSnap)
            {
                if (_lastSnapshotUpdate >= 0 && _lastSnapshotWallTime > 0.0)
                    snapWallGapMs = (float)((now - _lastSnapshotWallTime) * 1000.0);
                _lastSnapshotUpdate = snapUpdate;
                _lastSnapshotWallTime = now;
            }

            int frameNum = Time.frameCount;
            DisplayRing.Add(new DisplayFrameSample(
                now, frameNum, gapMs, mainWorkMs, renderThreadMs, gpuMs,
                gameHostMs, worldMs, effectsMs, poseClothMs, camerasMs, uiMs, modsMs, renderRecMs, otherMs, waitsMs,
                snapUpdate, snapTick, runningSpeed, newSnap, snapWallGapMs));

            int modCount = TelemetryProbe.ModCount;
            for (int i = 0; i < modCount; i++)
                ModRing.Record(TelemetryProbe.GetModId(i), TelemetryProbe.GetModName(i), now, frameNum, TelemetryProbe.GetModMs(i));

            TelemetryProbe.ResetFrame();
        }

        private void DrainNativeRows(FfxGame game, double nowSeconds)
        {
            int n = game.ReadTelemetry(_nativeBuf, _lastNativeSeq);
            if (n <= 0) return;
            double newestNativeS = _nativeBuf[n - 1].WallNs * 1e-9;
            if (!_hasNativeOffset)
            {
                _nativeTimeOffset = nowSeconds - newestNativeS;
                _hasNativeOffset = true;
            }
            else
            {
                // Keep alignment tight without introducing jitter (snap only on large drift > 50 ms).
                double drifted = nowSeconds - (newestNativeS + _nativeTimeOffset);
                if (Math.Abs(drifted) > 0.05) _nativeTimeOffset = nowSeconds - newestNativeS;
            }
            for (int i = 0; i < n; i++)
            {
                ref readonly var raw = ref _nativeBuf[i];
                double alignedTime = raw.WallNs * 1e-9 + _nativeTimeOffset;
                if (alignedTime > nowSeconds) alignedTime = nowSeconds;
                GameRing.Add(GameUpdateSample.FromNative(raw, alignedTime));
                _lastNativeSeq = raw.Seq;
            }
        }

        /// <summary>Exports the full rings as CSV. Returns the number of data rows written, or -1 on error.</summary>
        public int ExportCsv(string path, double windowSeconds = 10.0)
        {
            try
            {
                double now = Time.realtimeSinceStartupAsDouble;
                var display = new DisplayFrameSample[DisplayRing.Capacity];
                var game = new GameUpdateSample[GameRing.Capacity];
                int dn = windowSeconds > 0 ? DisplayRing.CopyWindow(now, windowSeconds, display) : CopyAllDisplay(display);
                int gn = windowSeconds > 0 ? GameRing.CopyWindow(now, windowSeconds, game) : CopyAllGame(game);
                var mods = new ModCsvRow[Math.Max(1, ModRing.ModCount * ModTimingRing.Capacity)];
                int mn = ModRing.CopyAllForCsv(now, windowSeconds > 0 ? windowSeconds : 3600.0, mods);
                return TelemetryCsv.WriteFile(path, display, dn, game, gn, mods, mn);
            }
            catch (Exception e)
            {
                Debug.LogError("ffx telemetry: CSV export failed: " + e.Message);
                return -1;
            }
        }

        private int CopyAllDisplay(DisplayFrameSample[] dst)
        {
            int n = Math.Min(DisplayRing.Count, dst.Length);
            for (int i = 0; i < n; i++) dst[i] = DisplayRing[i];
            return n;
        }

        private int CopyAllGame(GameUpdateSample[] dst)
        {
            int n = Math.Min(GameRing.Count, dst.Length);
            for (int i = 0; i < n; i++) dst[i] = GameRing[i];
            return n;
        }

        /// <summary>Captures a frozen game-thread summary for Bug Reports (<c>## Game thread</c>).</summary>
        internal GameThreadSnapshot CaptureGameThreadSnapshot(double nowSeconds, double windowSeconds, FfxGame game)
        {
            float speed = (float)game.RunningSpeed;
            if (!_active || GameRing.Count == 0)
            {
                float rate = Ticks.RateOver((float)Math.Min(windowSeconds, 2.0));
                return GameThreadSnapshot.FromWindow(windowSeconds, rate, speed, Array.Empty<GameUpdateSample>(), 0);
            }
            var copy = new GameUpdateSample[GameRing.Capacity];
            int n = GameRing.CopyWindow(nowSeconds, windowSeconds, copy);
            float tps = Ticks.RateOver((float)Math.Min(windowSeconds, 2.0));
            return GameThreadSnapshot.FromWindow(windowSeconds, tps, speed, copy, n);
        }

        private void FlushCliCsv()
        {
            if (_csvWritten || string.IsNullOrWhiteSpace(_csvPath)) return;
            _csvWritten = true;
            if (!TelemetryCsv.TryResolveCsvPath(_csvPath, Paths.Data, allowAbsolute: true, out string full))
            {
                Debug.LogError($"ffx telemetry: refused CSV path '{_csvPath}' (outside data folder)");
                return;
            }
            int rows = ExportCsv(full, windowSeconds: 0.0);
            Debug.Log($"ffx telemetry: wrote {rows} CSV rows to {full}");
        }

        private void OnApplicationQuit() => FlushCliCsv();

        private void OnDisable()
        {
            FlushCliCsv();
            SetActive(false);
        }

        private void OnDestroy()
        {
            FlushCliCsv();
            SetActive(false);
            if (Instance == this) Instance = null;
        }

        private static ProfilerRecorder TryRecorder(ProfilerCategory category, string name)
        {
            try { return ProfilerRecorder.StartNew(category, name); }
            catch (ArgumentException) { return default; }
        }

        private void OpenRecorders()
        {
            if (_recordersOpen) return;
            _main = TryRecorder(ProfilerCategory.Internal, "Main Thread");
            _presentWait = TryRecorder(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
            _present = TryRecorder(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
            _fps = TryRecorder(ProfilerCategory.Internal, "WaitForTargetFPS");
            _render = TryRecorder(ProfilerCategory.Render, "CPU Render Thread Frame Time");
            _gpu = TryRecorder(ProfilerCategory.Render, "GPU Frame Time");
            _recordersOpen = true;
        }

        private void CloseRecorders()
        {
            if (!_recordersOpen) return;
            _recordersOpen = false;
            if (_main.Valid) _main.Dispose();
            if (_presentWait.Valid) _presentWait.Dispose();
            if (_present.Valid) _present.Dispose();
            if (_fps.Valid) _fps.Dispose();
            if (_render.Valid) _render.Dispose();
            if (_gpu.Valid) _gpu.Dispose();
        }

        private static double Ms(ProfilerRecorder r) => r.Valid && r.LastValue > 0 ? r.LastValue * 1e-6 : 0.0;

        private static void OnUiBegin() => _uiPanelStart = Stopwatch.GetTimestamp();
        private static void OnUiEnd()
        {
            if (_uiPanelStart != 0L)
            {
                long dt = Stopwatch.GetTimestamp() - _uiPanelStart;
                if (dt > 0L) _uiPanelTicks += dt;
                _uiPanelStart = 0L;
            }
        }

        private static void OnRenderBegin() => _renderStart = Stopwatch.GetTimestamp();
        private static void OnRenderEnd()
        {
            if (_renderStart != 0L)
            {
                long dt = Stopwatch.GetTimestamp() - _renderStart;
                if (dt > 0L) _renderTicks += dt;
                _renderStart = 0L;
            }
        }

        private void InstallLoopHooks()
        {
            if (_loopHooked) return;
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            loop = StripLoopHooks(loop);
            loop = SpliceLoopHooks(loop);
            PlayerLoop.SetPlayerLoop(loop);
            _loopHooked = true;
        }

        private void RemoveLoopHooks()
        {
            if (!_loopHooked) return;
            _loopHooked = false;
            var loop = StripLoopHooks(PlayerLoop.GetCurrentPlayerLoop());
            PlayerLoop.SetPlayerLoop(loop);
        }

        private static PlayerLoopSystem SpliceLoopHooks(PlayerLoopSystem root)
        {
            if (root.subSystemList is not { } systems) return root;
            var list = new List<PlayerLoopSystem>(systems.Length + 4);
            for (int i = 0; i < systems.Length; i++)
            {
                var sub = SpliceLoopHooks(systems[i]);
                if (sub.type == typeof(PreLateUpdate.UIElementsUpdatePanels))
                {
                    list.Add(new PlayerLoopSystem { type = typeof(FrameTelemetryLoop), updateDelegate = UiBeginDelegate });
                    list.Add(sub);
                    list.Add(new PlayerLoopSystem { type = typeof(FrameTelemetryLoop), updateDelegate = UiEndDelegate });
                }
                else if (sub.type == typeof(PostLateUpdate.FinishFrameRendering))
                {
                    list.Add(new PlayerLoopSystem { type = typeof(FrameTelemetryLoop), updateDelegate = RenderBeginDelegate });
                    list.Add(sub);
                    list.Add(new PlayerLoopSystem { type = typeof(FrameTelemetryLoop), updateDelegate = RenderEndDelegate });
                }
                else
                {
                    list.Add(sub);
                }
            }
            root.subSystemList = list.ToArray();
            return root;
        }

        internal static bool HasLoopHooks(PlayerLoopSystem root)
        {
            if (root.type == typeof(FrameTelemetryLoop)) return true;
            if (root.subSystemList is not { } systems) return false;
            for (int i = 0; i < systems.Length; i++)
                if (HasLoopHooks(systems[i])) return true;
            return false;
        }

        private static PlayerLoopSystem StripLoopHooks(PlayerLoopSystem root)
        {
            if (root.subSystemList is not { } systems) return root;
            var list = new List<PlayerLoopSystem>(systems.Length);
            for (int i = 0; i < systems.Length; i++)
            {
                if (systems[i].type == typeof(FrameTelemetryLoop)) continue;
                list.Add(StripLoopHooks(systems[i]));
            }
            root.subSystemList = list.ToArray();
            return root;
        }
    }
}
