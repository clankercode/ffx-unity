using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// A <see cref="CausticsField"/> drawn into a single-channel texture, at the size and rate its user picks.
    /// Call <see cref="Update"/> once a frame (from Update or LateUpdate, outside the render pipeline); it draws
    /// when an update is due and allocates nothing. Two limits say when one is due: <see cref="UpdateRate"/> (so
    /// many a second) and <see cref="MinStep"/> (only once the pattern has moved so far).
    /// </summary>
    public sealed class CausticsTexture : IDisposable
    {
        private static Material _material;
        private static bool _materialLooked;
        /// <summary>The field's material (null when the shader is missing from the build).</summary>
        public static Material Material
        {
            get
            {
                if (_material == null && !_materialLooked)
                {
                    _materialLooked = true;
                    var shader = Resources.Load<Shader>("CausticsField");
                    if (shader != null && shader.isSupported) _material = CoreUtils.CreateEngineMaterial(shader);
                }
                return _material;
            }
        }

        private readonly CommandBuffer _cmd = new CommandBuffer { name = "Caustics texture" };
        private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();
        private readonly bool _highPrecision, _mips;
        private readonly TextureWrapMode _wrap;
        private RTHandle _texture;
        private double _drawnAt = double.NegativeInfinity;
        private double _drawnClock;
        private int _drawnVersion = -1;

        public CausticsField Field { get; }
        /// <summary>Updates a second; 0 draws on every <see cref="Update"/> (no stepping at any frame rate).</summary>
        public float UpdateRate { get; set; }
        /// <summary>
        /// The pattern is redrawn only once it has moved this many of the texture's pixels (by the field's
        /// <see cref="CausticsField.Pace"/>) or its settings have changed; 0 redraws on every <see cref="Update"/>.
        /// A slow field on a fast display then skips the frames in which nothing would visibly change.
        /// </summary>
        public float MinStep { get; set; }
        public RTHandle Texture => _texture;
        public int Width => _texture != null ? _texture.rt.width : 0;
        public int Height => _texture != null ? _texture.rt.height : 0;
        /// <summary>Draws so far (for tests and the cost check).</summary>
        public int Draws { get; private set; }

        /// <param name="highPrecision">R16 instead of R8, for uses that read fine steps (a height or a distortion).</param>
        /// <param name="mips">A mip chain, made on each draw, so a smaller view of the texture doesn't shimmer.</param>
        /// <param name="wrap">Repeat with a tileable field, otherwise clamp or mirror.</param>
        public CausticsTexture(CausticsField field, int width, int height, bool highPrecision = false, bool mips = true,
            float updateRate = 0, TextureWrapMode wrap = TextureWrapMode.Mirror)
        {
            Field = field ?? throw new ArgumentNullException(nameof(field));
            _highPrecision = highPrecision; _mips = mips; _wrap = wrap;
            UpdateRate = updateRate;
            Resize(width, height);
        }

        /// <summary>The single-channel format this device can draw into, falling back to RGBA.</summary>
        public static GraphicsFormat FormatFor(bool highPrecision)
        {
            const GraphicsFormatUsage use = GraphicsFormatUsage.Render | GraphicsFormatUsage.Sample;
            if (highPrecision && SystemInfo.IsFormatSupported(GraphicsFormat.R16_UNorm, use)) return GraphicsFormat.R16_UNorm;
            if (SystemInfo.IsFormatSupported(GraphicsFormat.R8_UNorm, use)) return GraphicsFormat.R8_UNorm;
            return GraphicsFormat.R8G8B8A8_UNorm;
        }

        /// <summary>Reallocates the texture when the size changes (not for every frame).</summary>
        public void Resize(int width, int height)
        {
            width = Mathf.Max(1, width); height = Mathf.Max(1, height);
            if (_texture != null && _texture.rt.width == width && _texture.rt.height == height) return;
            _texture?.Release();
            _texture = RTHandles.Alloc(width, height, colorFormat: FormatFor(_highPrecision), filterMode: FilterMode.Trilinear,
                wrapMode: _wrap, useMipMap: _mips, autoGenerateMips: false, name: "Caustics");
            _drawnAt = double.NegativeInfinity;
            _drawnVersion = -1;
        }

        /// <summary>
        /// Moves the field's clock on and draws it when an update is due. Returns whether it drew.
        /// </summary>
        public bool Update(bool force = false)
        {
            Field.Tick();
            if (_texture == null || Material == null) return false;
            double now = Time.unscaledTimeAsDouble;
            if (!RedrawDue(force, _drawnVersion != Field.Version, UpdateRate, now - _drawnAt, MinStep,
                    Field.MovedSince(_drawnClock) * _texture.rt.height)) return false;
            _drawnAt = now;
            Draw();
            return true;
        }

        /// <summary>
        /// Whether to draw now. A forced draw and changed settings always draw; otherwise not sooner than the update
        /// rate allows (0: no limit), and not before the pattern has moved <paramref name="minStep"/> pixels (0: no limit).
        /// </summary>
        internal static bool RedrawDue(bool force, bool changed, float updateRate, double sinceDrawn, float minStep, float movedPixels)
        {
            if (force || changed) return true;
            if (updateRate > 0 && sinceDrawn < 1.0 / updateRate) return false;
            return minStep <= 0 || movedPixels >= minStep;
        }

        /// <summary>Draws the field at its current clock, whatever the update rate.</summary>
        public void Draw()
        {
            if (_texture == null || Material == null) return;
            Field.Apply(_block);
            _cmd.Clear();
            _cmd.SetRenderTarget(_texture.rt, 0);
            _cmd.DrawProcedural(Matrix4x4.identity, Material, 0, MeshTopology.Triangles, 3, 1, _block);
            if (_mips) _cmd.GenerateMips(_texture.rt);
            Graphics.ExecuteCommandBuffer(_cmd);
            _drawnClock = Field.Clock; _drawnVersion = Field.Version;
            Draws++;
        }

        public void Dispose()
        {
            _texture?.Release();
            _texture = null;
            _cmd.Release();
        }
    }
}
