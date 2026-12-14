#nullable enable
using System;
using System.Threading.Tasks;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Lane B121: session cache of FFX's own 2D menu item icons, read at run time from the player's install
    /// (<c>menu_us/d3d11/icon.dds.phyre</c>, sheet <c>0x3dc0</c>, mapped by <c>item.bin</c> byte <c>+0x14</c> via
    /// <c>ffxu_item_icon</c>). Never shipped or committed; decoded once asynchronously on a background worker and
    /// cached for the session with zero per-frame decode or allocation.
    /// </summary>
    public static class ItemIcons
    {
        public const string AtlasPath = "ffx_data/gamedata/ps3data/menu_us/d3d11/icon.dds.phyre";
        public const string FallbackAtlasPath = "ffx_data/gamedata/ps3data/menu/d3d11/icon.dds.phyre";

        /// <summary>
        /// Lane B329: localized VBF path for sheet <c>0x3dc0</c> (<c>icon.dds.phyre</c>) matching
        /// <c>TOGetShapTextureName</c> (<c>0x008ac8c0</c>).
        /// </summary>
        internal static string AtlasPathForLanguage(int language) =>
            "ffx_data/gamedata/ps3data/" + LocalizedAssets.MenuFolderForLanguage(language) + "/d3d11/icon.dds.phyre";
        public const int Columns = 17;
        public const float CellWidth = 15f;
        public const float CellHeight = 18f;
        public const float SheetWidth = 256f;
        public const float SheetHeight = 128f;
        /// <summary>Highest valid cell index on the 256 × 128 sheet (17 columns × 7 rows = 119 cells).</summary>
        public const int MaxIconIndex = 118;

        private const short Unknown = -2;
        private static readonly short[] CachedIds = MakeUnknown();
        private static Texture2D? _atlas;
        private static Task<TextureResult?>? _loadTask;
        private static int _loadStage; // 0 idle, 1 localized requested, 2 menu_us fallback, 3 menu fallback, 4 finished/failed
        private static int _loadedLanguage = -1;
        private static int _requestedLanguage = -1;
        private static bool _quittingHooked;
        private static Func<int, int>? _testLookup;
        private static bool _ownsAtlas = true;

        private static short[] MakeUnknown()
        {
            var a = new short[256];
            for (int i = 0; i < a.Length; i++) a[i] = Unknown;
            return a;
        }

        /// <summary>The cached HD icon atlas texture (bottom-up Unity Texture2D), or null before it finishes loading.</summary>
        public static Texture2D? Atlas => _atlas;

        /// <summary>True once the icon sheet texture is uploaded and ready to sample.</summary>
        public static bool Ready => _atlas != null;

        /// <summary>Bumps whenever <see cref="Atlas"/> becomes ready or changes (for views to bind once loaded).</summary>
        public static int AtlasVersion { get; private set; }

        /// <summary>
        /// UV rectangle in Unity bottom-up texture coordinates for <paramref name="iconIndex"/> on sheet <c>0x3dc0</c>
        /// (17 icons per row of 15 × 18 logical texels over 256 × 128, matching <c>cross_menu_icon_uv</c>), inset half
        /// a texel on each edge so bilinear filtering never bleeds from neighbouring icons.
        /// </summary>
        public static Rect IconUv(int iconIndex, int texWidth, int texHeight)
        {
            if (iconIndex < 0 || iconIndex > MaxIconIndex || texWidth <= 0 || texHeight <= 0)
                return default;
            int col = iconIndex % Columns;
            int row = iconIndex / Columns;
            float halfX = 0.5f / texWidth;
            float halfY = 0.5f / texHeight;
            float u0 = (col * CellWidth) / SheetWidth + halfX;
            float u1 = (col * CellWidth + CellWidth) / SheetWidth - halfX;
            // D3D11/DDS rows run top-down; the uploaded Unity Texture2D is flipped bottom-up.
            float vTop = 1f - (row * CellHeight) / SheetHeight - halfY;
            float vBot = 1f - (row * CellHeight + CellHeight) / SheetHeight + halfY;
            if (u1 <= u0 || vTop <= vBot) return default;
            return new Rect(u0, vBot, u1 - u0, vTop - vBot);
        }

        /// <summary>
        /// Maps a game item id (<c>0x2000..0x20ff</c>) to its 2D menu icon index (<c>0..118</c>), cached for the
        /// session. Returns <c>-1</c> for non-items, unknown ids, or before the archive opens.
        /// </summary>
        public static int IconOf(int itemId)
        {
            if ((itemId >> 12) != 2) return -1;
            int slot = itemId & 0x0fff;
            if ((uint)slot >= (uint)CachedIds.Length) return -1;
            short cached = CachedIds[slot];
            if (cached != Unknown) return cached;

            if (_testLookup != null)
            {
                int mapped = _testLookup(itemId);
                short val = mapped >= 0 && mapped <= MaxIconIndex ? (short)mapped : (short)-1;
                CachedIds[slot] = val;
                return val;
            }

            if (StateView3D.Instance?.Library is not { Open: true }) return -1;
            if (GameHost.Instance?.Game is not { } game) return -1;
            EnsureLoading();
            int icon = game.ItemIcon(itemId);
            short stored = icon >= 0 && icon <= MaxIconIndex ? (short)icon : (short)-1;
            CachedIds[slot] = stored;
            return stored;
        }

        /// <summary>
        /// Advances the one-time asynchronous icon-sheet load (and reloads if the game's language changes).
        /// Fast zero-alloc no-op once loaded for the active language.
        /// </summary>
        internal static void Tick()
        {
            if (!_ownsAtlas) return;
            int lang = ActiveLanguage();
            int currentLang = _atlas != null ? _loadedLanguage : _requestedLanguage;
            if (_loadStage >= 4 && (lang < 0 || lang == currentLang)) return;
            EnsureLoading();
        }

        private static int ActiveLanguage()
        {
            if (GameHost.Instance?.View.Current is not { } snap) return -1;
            int lang = snap.World.Language;
            return lang == LocalizedAssets.UnknownLanguage ? -1 : lang;
        }

        internal static void EnsureLoading()
        {
            if (!_ownsAtlas) return;
            int lang = ActiveLanguage();
            if (_loadStage >= 4)
            {
                int currentLang = _atlas != null ? _loadedLanguage : _requestedLanguage;
                if (lang < 0 || lang == currentLang) return;
                _loadStage = 0;
                _loadTask = null;
            }

            if (_loadTask != null)
            {
                if (!_loadTask.IsCompleted) return;
                var done = _loadTask;
                _loadTask = null;
                var r = done.IsCompletedSuccessfully ? done.Result : null;
                if (r != null && r.width > 0 && r.height > 0 && r.Pixels.LongLength == 4L * r.width * r.height)
                {
                    UploadAtlas(r);
                    return;
                }
                if (StateView3D.Instance?.TextureRequests is { } fallbackFetch)
                {
                    string requestedFolder = LocalizedAssets.MenuFolderForLanguage(_requestedLanguage);
                    if (_loadStage == 1 && !string.Equals(requestedFolder, "menu_us", StringComparison.Ordinal))
                    {
                        _loadStage = 2;
                        _loadTask = fallbackFetch.Request("runtime", AtlasPath, 0);
                        return;
                    }
                    if (_loadStage <= 2 && !string.Equals(requestedFolder, "menu", StringComparison.Ordinal))
                    {
                        _loadStage = 3;
                        _loadTask = fallbackFetch.Request("runtime", FallbackAtlasPath, 0);
                        return;
                    }
                }
                _loadStage = 4;
                return;
            }

            if (lang < 0) return;
            if (StateView3D.Instance?.Library is not { Open: true } lib) return;
            if (lib.TextureRequests is not { } fetch) return;
            _requestedLanguage = lang;
            _loadStage = 1;
            _loadTask = fetch.Request("runtime", AtlasPathForLanguage(lang), 0);
        }

        private static void UploadAtlas(TextureResult r)
        {
            FlipRows(r.Pixels, r.width, r.height);
            var tex = new Texture2D(r.width, r.height, TextureFormat.RGBA32, true, false)
            {
                name = "FFXU item icons",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            tex.SetPixelData(r.Pixels, 0);
            tex.Apply(true, true);
            if (_atlas != null && _ownsAtlas)
            {
                if (Application.isPlaying) Object.Destroy(_atlas);
                else Object.DestroyImmediate(_atlas);
            }
            _atlas = tex;
            _ownsAtlas = true;
            _loadedLanguage = _requestedLanguage;
            _loadStage = 4;
            AtlasVersion++;
            if (!_quittingHooked)
            {
                _quittingHooked = true;
                Application.quitting += Release;
            }
        }

        private static void FlipRows(byte[] pixels, int width, int height)
        {
            int stride = width * 4;
            var row = new byte[stride];
            for (int y = 0; y < height / 2; y++)
            {
                int a = y * stride;
                int b = (height - 1 - y) * stride;
                Buffer.BlockCopy(pixels, a, row, 0, stride);
                Buffer.BlockCopy(pixels, b, pixels, a, stride);
                Buffer.BlockCopy(row, 0, pixels, b, stride);
            }
        }

        internal static void Release()
        {
            if (_atlas != null && _ownsAtlas)
            {
                if (Application.isPlaying) Object.Destroy(_atlas);
                else Object.DestroyImmediate(_atlas);
            }
            _atlas = null;
            _ownsAtlas = true;
            _loadTask = null;
            _loadStage = 0;
            _loadedLanguage = -1;
            _requestedLanguage = -1;
            for (int i = 0; i < CachedIds.Length; i++) CachedIds[i] = Unknown;
            AtlasVersion++;
        }

        /// <summary>EditMode tests: installs a synthetic atlas and item-to-icon lookup without the live archive.</summary>
        internal static void SetForTest(Texture2D? atlas, Func<int, int>? lookup)
        {
            Release();
            _atlas = atlas;
            _ownsAtlas = false;
            _testLookup = lookup;
            _loadStage = atlas != null ? 4 : 0;
            AtlasVersion++;
        }

        internal static void ResetForTest()
        {
            _testLookup = null;
            Release();
        }
    }

    /// <summary>
    /// Draws one 2D item icon sampled from <see cref="ItemIcons.Atlas"/> (one textured quad, rebuilt only when the
    /// icon index or atlas texture changes; zero per-frame allocation).
    /// </summary>
    internal sealed class ItemIconElement : VisualElement
    {
        private int _icon = -1;
        private Texture2D? _boundAtlas;

        internal int IconIndex => _icon;
        internal bool Shown => _icon >= 0 && _boundAtlas != null;

        internal ItemIconElement()
        {
            pickingMode = PickingMode.Ignore;
            AddToClassList("ui-item-icon");
            generateVisualContent += Generate;
            Ui.Show(this, false);
        }

        internal void SetIcon(int iconIndex)
        {
            if (iconIndex >= 0 && ItemIcons.Atlas == null) ItemIcons.EnsureLoading();
            var tex = iconIndex >= 0 ? ItemIcons.Atlas : null;
            bool show = iconIndex >= 0 && tex != null;
            Ui.Show(this, show);
            if (iconIndex != _icon || !ReferenceEquals(tex, _boundAtlas))
            {
                _icon = iconIndex;
                _boundAtlas = tex;
                if (show) MarkDirtyRepaint();
            }
        }

        private void Generate(MeshGenerationContext context)
        {
            if (_icon < 0 || _boundAtlas == null) return;
            var r = contentRect;
            if (r.width < 1f || r.height < 1f) return;
            var uv = ItemIcons.IconUv(_icon, _boundAtlas.width, _boundAtlas.height);
            if (uv.width <= 0f || uv.height <= 0f) return;
            var mesh = context.Allocate(4, 6, _boundAtlas);
            var tint = new Color32(255, 255, 255, 255);
            // Element y runs down, Texture2D v runs up.
            mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMin, r.yMin, Vertex.nearZ), tint = tint, uv = new Vector2(uv.xMin, uv.yMax) });
            mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMax, r.yMin, Vertex.nearZ), tint = tint, uv = new Vector2(uv.xMax, uv.yMax) });
            mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMax, r.yMax, Vertex.nearZ), tint = tint, uv = new Vector2(uv.xMax, uv.yMin) });
            mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMin, r.yMax, Vertex.nearZ), tint = tint, uv = new Vector2(uv.xMin, uv.yMin) });
            mesh.SetNextIndex(0); mesh.SetNextIndex(1); mesh.SetNextIndex(2);
            mesh.SetNextIndex(0); mesh.SetNextIndex(2); mesh.SetNextIndex(3);
        }
    }
}
