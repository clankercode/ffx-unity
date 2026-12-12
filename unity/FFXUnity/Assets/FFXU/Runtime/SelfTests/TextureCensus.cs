// FFXU (lane B248 review, item 1): which textures appear or are re-created in the frames after a battle return, and
// what a new render texture holds at the end of the frame it first appears in (colour bars = memory never written).
#nullable enable

using System.Collections.Generic;
using System.IO;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// A diagnostic for <c>--selftest-results-load-flash --rlf-census=DIR</c>. <see cref="Baseline"/> notes every
    /// texture alive before a battle ends; each <see cref="Scan"/> logs every texture that is new since, and every render
    /// texture whose GPU surface was re-made (its size, format or created state changed: what it held is gone). A new or
    /// re-made 2D colour render texture is read back once, at the end of that frame, and saved as a JPEG with the share
    /// of strongly saturated pixels (a stripe pattern from memory never written shows as a high share). Costly: only for
    /// the frames it is asked to watch.
    /// </summary>
    internal sealed class TextureCensus
    {
        private readonly struct RtState
        {
            internal readonly bool Created;
            internal readonly int W, H;
            internal readonly UnityEngine.Experimental.Rendering.GraphicsFormat Format;
            internal RtState(RenderTexture r) { Created = r.IsCreated(); W = r.width; H = r.height; Format = r.graphicsFormat; }
            internal bool Same(in RtState o) => Created == o.Created && W == o.W && H == o.H && Format == o.Format;
        }

        private readonly HashSet<int> _known = new();
        private readonly Dictionary<int, RtState> _rts = new();
        private readonly StreamWriter _log;
        private readonly string _dir;
        private int _shots;
        private bool _closed;
        // the effect draws of the last few frames (frame -> text), written out for a frame the screen check flags
        private readonly Dictionary<int, string> _fx = new();
        private readonly System.Text.StringBuilder _fxText = new();
        private StreamWriter? _fxLog;
        internal int NewTextures { get; private set; }
        internal int Remade { get; private set; }
        internal int Saturated { get; private set; }
        internal int Pending;

        internal TextureCensus(string dir)
        {
            _dir = dir;
            Directory.CreateDirectory(dir);
            _log = new StreamWriter(Path.Combine(dir, "census.csv")) { AutoFlush = true };
            _log.WriteLine("battle,phase,frame,update,event,id,type,name,w,h,format,created,extra");
        }

        internal void Baseline()
        {
            _known.Clear();
            _rts.Clear();
            foreach (var t in Resources.FindObjectsOfTypeAll<Texture>())
            {
                _known.Add(t.GetInstanceID());
                if (t is RenderTexture r) _rts[r.GetInstanceID()] = new RtState(r);
            }
            _log.WriteLine($"0,baseline,{Time.frameCount},0,baseline,0,,,{_known.Count},{_rts.Count},,,");
        }

        internal void Scan(int battle, string phase, uint update)
        {
            foreach (var t in Resources.FindObjectsOfTypeAll<Texture>())
            {
                int id = t.GetInstanceID();
                bool isNew = _known.Add(id);
                if (t is RenderTexture r)
                {
                    var now = new RtState(r);
                    bool remade = !isNew && _rts.TryGetValue(id, out var was) && !was.Same(now) && now.Created;
                    _rts[id] = now;
                    if (isNew || remade)
                    {
                        if (isNew) NewTextures++; else Remade++;
                        Write(battle, phase, update, isNew ? "new" : "remade", r, $"{r.graphicsFormat}", r.IsCreated(),
                            $"depth={r.depthStencilFormat} aa={r.antiAliasing} dim={r.dimension} rw={r.enableRandomWrite}");
                        Read(battle, phase, r);
                    }
                }
                else if (isNew)
                {
                    NewTextures++;
                    string fmt = t is Texture2D t2 ? $"{t2.graphicsFormat}" : t.graphicsFormat.ToString();
                    Write(battle, phase, update, "new", t, fmt, true, $"upd={t.updateCount}");
                }
            }
        }

        private void Write(int battle, string phase, uint update, string ev, Texture t, string fmt, bool created, string extra)
            => _log.WriteLine($"{battle},{phase},{Time.frameCount},{update},{ev},{t.GetInstanceID()},{t.GetType().Name},"
                + $"\"{t.name.Replace('"', '\'')}\",{t.width},{t.height},{fmt},{created},{extra}");

        private void Read(int battle, string phase, RenderTexture r)
        {
            if (!r.IsCreated() || r.dimension != TextureDimension.Tex2D || r.bindTextureMS || r.width < 8 || r.height < 8
                || r.graphicsFormat == UnityEngine.Experimental.Rendering.GraphicsFormat.None || _shots >= 400) return;
            int id = r.GetInstanceID(), frame = Time.frameCount, n = _shots++;
            string name = r.name, file = Path.Combine(_dir, $"b{battle}-{phase}-f{frame}-{id}.jpg");
            int w = r.width, h = r.height;
            Pending++;
            AsyncGPUReadback.Request(r, 0, TextureFormat.RGBA32, req =>
            {
                Pending--;
                if (_closed) return;
                if (req.hasError) { _log.WriteLine($"{battle},{phase},{frame},0,readback-error,{id},,\"{name}\",{w},{h},,,"); return; }
                var px = req.GetData<byte>();
                int sat = 0, lit = 0, total = px.Length / 4;
                for (int i = 0; i < px.Length; i += 4)
                {
                    int a = px[i], b = px[i + 1], c = px[i + 2];
                    int mx = Mathf.Max(a, Mathf.Max(b, c)), mn = Mathf.Min(a, Mathf.Min(b, c));
                    if (mx > 24) lit++;
                    if (mx > 77 && mx - mn > 0.6f * mx) sat++;
                }
                float share = total > 0 ? (float)sat / total : 0f;
                if (share > 0.05f) Saturated++;
                _log.WriteLine($"{battle},{phase},{frame},0,content,{id},,\"{name}\",{w},{h},,,"
                    + $"sat={share:F4} lit={(total > 0 ? (float)lit / total : 0f):F4} file={Path.GetFileName(file)}");
                var copy = new NativeArray<byte>(px, Allocator.Persistent);
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        var jpg = ImageConversion.EncodeNativeArrayToJPG(copy,
                            UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm, (uint)w, (uint)h, 0, 80);
                        File.WriteAllBytes(file, jpg.ToArray());
                        jpg.Dispose();
                    }
                    finally { copy.Dispose(); }
                });
            });
        }

        private int _frameShots;
        internal int FlaggedFrames { get; private set; }

        /// <summary>The finished frame: the share of strongly saturated pixels (the field here is grey-blue, the bolts
        /// white), logged every frame; a frame over 0.2% is saved.</summary>
        internal void ScreenFrame(int battle, string phase, uint update)
        {
            int w = Screen.width, h = Screen.height, frame = Time.frameCount;
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
            Pending++;
            AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, req =>
            {
                Pending--;
                RenderTexture.ReleaseTemporary(rt);
                if (req.hasError || _closed) return;
                var px = req.GetData<byte>();
                int sat = 0, total = px.Length / 4;
                for (int i = 0; i < px.Length; i += 4)
                {
                    int a = px[i], b = px[i + 1], c = px[i + 2];
                    int mx = Mathf.Max(a, Mathf.Max(b, c)), mn = Mathf.Min(a, Mathf.Min(b, c));
                    if (mx > 77 && mx - mn > 0.6f * mx) sat++;
                }
                float share = total > 0 ? (float)sat / total : 0f;
                string file = "";
                if (share > 0.002f)
                {
                    FlaggedFrames++;
                    // the "after" phase logs at the end of the frame (this frame's capture); the "field" phase logs
                    // before LateUpdate, so this frame's capture is in the next frame's entry: both are written
                    _fxLog ??= new StreamWriter(Path.Combine(_dir, "fx-flagged.txt")) { AutoFlush = true };
                    _fxLog.WriteLine($"=== b{battle} {phase} frame {frame} sat={share:F5}");
                    for (int f = frame; f <= frame + 1; f++)
                        if (_fx.TryGetValue(f, out var fx)) { _fxLog.WriteLine($"--- logged at frame {f}"); _fxLog.Write(fx); }
                    if (_frameShots++ < 80)
                    {
                        file = Path.Combine(_dir, $"frame-b{battle}-{phase}-f{frame}.jpg");
                        var copy = new NativeArray<byte>(px, Allocator.Persistent);
                        string f = file;
                        System.Threading.Tasks.Task.Run(() =>
                        {
                            try
                            {
                                var jpg = ImageConversion.EncodeNativeArrayToJPG(copy,
                                    UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, 85);
                                File.WriteAllBytes(f, jpg.ToArray());
                                jpg.Dispose();
                            }
                            finally { copy.Dispose(); }
                        });
                    }
                }
                _log.WriteLine($"{battle},{phase},{frame},{update},screen,0,,,{w},{h},,,sat={share:F5} file={Path.GetFileName(file)}");
            });
        }

        /// <summary>The effect draws shown this frame (<see cref="Effects.EffectDrawView.CensusDraws"/>), kept for a few
        /// frames: written to <c>fx-flagged.txt</c> for a frame the screen check flags, and every 30th frame to
        /// <c>fx-sample.txt</c> as a clean reference.</summary>
        internal void EffectDraws(int battle, string phase)
        {
            var view = Effects.EffectsRuntime.Instance?.Draw;
            if (view == null) return;
            _fxText.Clear();
            view.CensusDraws(l => _fxText.AppendLine(l));
            int frame = Time.frameCount;
            string text = _fxText.ToString();
            _fx[frame] = text;
            _fx.Remove(frame - 12);
            if (frame % 30 == 0)
                File.AppendAllText(Path.Combine(_dir, "fx-sample.txt"), $"=== b{battle} {phase} frame {frame}\n" + text);
        }

        internal void Close(string summary)
        {
            _closed = true;
            _fxLog?.Dispose();
            _log.WriteLine($"0,summary,{Time.frameCount},0,summary,0,,\"{summary}\",,,,,");
            _log.Dispose();
        }
    }
}
