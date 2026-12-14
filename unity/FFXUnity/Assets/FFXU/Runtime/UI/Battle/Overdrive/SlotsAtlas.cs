#nullable enable
using System;
using System.Threading.Tasks;
using FFXU.Interop;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FFXU.Runtime.UI.Battle.Overdrive
{
    /// <summary>
    /// Lazily fetches Wakka's three HD <c>256×128</c> reel symbol sheets (<c>15072_19</c>, <c>15104_19</c>,
    /// <c>15136_19</c>) from the player's <c>FFX_Data.vbf</c> at runtime via
    /// <see cref="StateView3D.Instance"/>.<c>Library.TextureRequests</c> and packs them into a single non-mipmapped
    /// <c>512×256</c> RGBA32 Unity <see cref="Texture2D"/> atlas so all visible symbols draw in one UI Toolkit mesh
    /// batch. Never ships or commits game assets.
    /// </summary>
    internal sealed class SlotsAtlas : IDisposable
    {
        internal const int AtlasWidth = 512;
        internal const int AtlasHeight = 256;
        internal const int SheetWidth = 256;
        internal const int SheetHeight = 128;
        internal const int GlyphWidth = 128;
        internal const int GlyphHeight = 64;

        private const int AllSheetsMask = (1 << SlotsLogic.SheetCount) - 1;
        private const float InsetX = 1.0f / AtlasWidth;
        private const float InsetY = 1.5f / AtlasHeight;

        private readonly struct GlyphSlot
        {
            internal readonly byte Sheet;
            internal readonly byte Col;
            internal readonly byte D3dRow;

            internal GlyphSlot(byte sheet, byte col, byte d3dRow)
            {
                Sheet = sheet;
                Col = col;
                D3dRow = d3dRow;
            }
        }

        // Verified quadrant map (sheet 0..2, col 0=left/1=right, d3dRow 0=top/1=bottom):
        //   0 Fire:(0,0,1)  1 Ice:(0,1,1)  2 Water:(1,0,1)  3 Lightning:(2,0,0)  4 Miss:(1,0,0)
        //   5 1Hit:(1,1,1)  6 2Hit:(2,0,1) 7 Skull:(0,1,0)  8 Hourglass:(1,1,0)  9 Down:(0,0,0)  10 Aurochs:(2,1,0)
        private static readonly GlyphSlot[] GlyphSlots = new GlyphSlot[]
        {
            new GlyphSlot(0, 0, 1), // 0: Fire
            new GlyphSlot(0, 1, 1), // 1: Ice
            new GlyphSlot(1, 0, 1), // 2: Water
            new GlyphSlot(2, 0, 0), // 3: Lightning
            new GlyphSlot(1, 0, 0), // 4: Miss
            new GlyphSlot(1, 1, 1), // 5: 1 Hit
            new GlyphSlot(2, 0, 1), // 6: 2 Hit
            new GlyphSlot(0, 1, 0), // 7: Skull
            new GlyphSlot(1, 1, 0), // 8: Hourglass
            new GlyphSlot(0, 0, 0), // 9: Down
            new GlyphSlot(2, 1, 0), // 10: Aurochs
        };

        private static readonly Rect[] GlyphUvs = BuildGlyphUvs();

        private Texture2D? _atlas;
        private bool _ownsAtlas;
        private bool _atlasReadable;
        private byte[]? _staging;
        private readonly Task<TextureResult?>?[] _tasks = new Task<TextureResult?>?[SlotsLogic.SheetCount];
        private readonly byte[] _stage = new byte[SlotsLogic.SheetCount]; // 0 idle, 1 primary, 2 fallback, 3 done
        private int _loadedMask;
        private int _stagedMask;
        private int _inFlight;
        private int _magicId;
        private int _batchMagicId;
        private int _language = -1;
        private int _batchLanguage = -1;
        private bool _reloading;
        private int _version;
        private bool _quittingHooked;

        /// <summary>Packed <c>512×256</c> RGBA32 atlas texture, or null until at least one sheet uploads (or test atlas is set).</summary>
        internal Texture2D? Texture => _atlas;

        /// <summary>True once all three sheets have been packed into <see cref="Texture"/> (or a test atlas is installed).</summary>
        internal bool Ready => _atlas != null && _loadedMask == AllSheetsMask;

        /// <summary>Increments whenever <see cref="Texture"/> or loaded sheet coverage changes.</summary>
        internal int Version => _version;

        /// <summary>True when <see cref="Texture"/> has decoded pixels for <paramref name="glyph"/>'s sheet.</summary>
        internal bool HasGlyph(byte glyph)
        {
            if (_atlas == null || glyph >= GlyphSlots.Length) return false;
            return (_loadedMask & (1 << GlyphSlots[glyph].Sheet)) != 0;
        }

        /// <summary>Looks up the verified <c>(sheet, col, d3dRow)</c> quadrant for symbol <paramref name="glyph"/> (<c>0..10</c>).</summary>
        internal static bool TryGetGlyphSlot(int glyph, out int sheet, out int col, out int d3dRow)
        {
            if ((uint)glyph >= (uint)GlyphSlots.Length)
            {
                sheet = col = d3dRow = 0;
                return false;
            }
            var s = GlyphSlots[glyph];
            sheet = s.Sheet;
            col = s.Col;
            d3dRow = s.D3dRow;
            return true;
        }

        /// <summary>
        /// Unity bottom-up UV rectangle for symbol <paramref name="glyph"/> (<c>0..10</c>) on the <c>512×256</c> atlas,
        /// inset by 1 texel horizontally and 1.5 texels vertically so bilinear filtering never bleeds across quadrants.
        /// </summary>
        internal static Rect GlyphUv(int glyph) =>
            (uint)glyph < (uint)GlyphUvs.Length ? GlyphUvs[glyph] : default;

        /// <summary>Origin pixel <c>(slotX0, slotY0)</c> of sheet <paramref name="sheetIndex"/> (<c>0..2</c>) in bottom-up atlas space.</summary>
        internal static void SheetOrigin(int sheetIndex, out int slotX0, out int slotY0)
        {
            slotX0 = sheetIndex == 1 ? SheetWidth : 0;
            slotY0 = sheetIndex == 2 ? SheetHeight : 0;
        }

        /// <summary>
        /// Copies one top-row-first RGBA8 source sheet into its Y-flipped bottom-up <c>256×128</c> quadrant of
        /// <paramref name="dstAtlas"/> (<c>512×256×4</c> bytes).
        /// </summary>
        internal static void PackSheet(byte[] dstAtlas, int sheetIndex, byte[] srcPixels, int srcWidth, int srcHeight)
        {
            if (dstAtlas == null || srcPixels == null) return;
            if ((uint)sheetIndex >= (uint)SlotsLogic.SheetCount) return;
            if (srcWidth <= 0 || srcHeight <= 0) return;
            if (dstAtlas.Length < AtlasWidth * AtlasHeight * 4) return;
            if (srcPixels.LongLength < 4L * srcWidth * srcHeight) return;

            SheetOrigin(sheetIndex, out int slotX0, out int slotY0);
            int dstRowBytes = AtlasWidth * 4;

            if (srcWidth == SheetWidth && srcHeight == SheetHeight)
            {
                int srcRowBytes = SheetWidth * 4;
                for (int srcY = 0; srcY < SheetHeight; srcY++)
                {
                    int dstY = slotY0 + (SheetHeight - 1 - srcY);
                    int dstOffset = dstY * dstRowBytes + slotX0 * 4;
                    Buffer.BlockCopy(srcPixels, srcY * srcRowBytes, dstAtlas, dstOffset, srcRowBytes);
                }
                return;
            }

            // Resample gracefully if a mod or texture pack supplies non-256x128 sheet dimensions.
            for (int y = 0; y < SheetHeight; y++)
            {
                int srcY = (int)((long)y * srcHeight / SheetHeight);
                int dstY = slotY0 + (SheetHeight - 1 - y);
                int srcRow = srcY * srcWidth * 4;
                int dstRow = dstY * dstRowBytes + slotX0 * 4;
                for (int x = 0; x < SheetWidth; x++)
                {
                    int srcX = (int)((long)x * srcWidth / SheetWidth);
                    int si = srcRow + srcX * 4;
                    int di = dstRow + x * 4;
                    dstAtlas[di] = srcPixels[si];
                    dstAtlas[di + 1] = srcPixels[si + 1];
                    dstAtlas[di + 2] = srcPixels[si + 2];
                    dstAtlas[di + 3] = srcPixels[si + 3];
                }
            }
        }

        /// <summary>
        /// Lazily starts asynchronous VBF decode requests for any unrequested reel sheets. Safe no-op when
        /// <see cref="StateView3D.Instance"/> or <see cref="ClassicLibrary"/> is unavailable, or once loading is complete.
        /// Supports switching localized texture sets cleanly without modifying finalized non-readable textures and
        /// recovers from earlier transient failures when a new <paramref name="magicId"/> arrives.
        /// </summary>
        internal void EnsureLoading(int magicId, int language = 1)
        {
            // Never overwrite an externally supplied test atlas.
            if (_atlas != null && !_ownsAtlas) return;

            int requestMagic = magicId > 0 ? magicId : SlotsLogic.FallbackMagicId;
            bool needSwitch = (magicId > 0 && magicId != _magicId)
                || (_batchMagicId > 0 && _batchLanguage >= 0 && !SameLanguageSheets(_batchMagicId, _batchLanguage, requestMagic, language));
            if (needSwitch)
            {
                bool sameGroup = _batchMagicId > 0 && _batchLanguage >= 0
                    && SameLanguageSheets(_batchMagicId, _batchLanguage, requestMagic, language);
                if (_loadedMask == AllSheetsMask && sameGroup && !_reloading)
                {
                    // Identical localized sheets (e.g. land/underwater pair 697 <-> 698): latch without redownloading.
                    _magicId = magicId;
                    _language = language;
                    return;
                }
                if (sameGroup && _inFlight > 0)
                {
                    // Already decoding this language group (e.g. fallback 697 started before magicId arrived).
                    _magicId = magicId;
                    _language = language;
                    return;
                }

                var fetchCheck = GetTextureFetcher();
                if (fetchCheck == null) return;

                if (_atlas != null)
                {
                    // Keep the existing atlas visible while staging replacement sheets for the new magicId.
                    if (_atlasReadable)
                    {
                        _atlas.Apply(false, true);
                        _atlasReadable = false;
                    }
                    _reloading = true;
                }
                else
                {
                    _reloading = false;
                }

                _magicId = magicId;
                _batchMagicId = requestMagic;
                _language = language;
                _batchLanguage = language;
                _staging = null;
                _stagedMask = 0;
                _inFlight = 0;
                for (int i = 0; i < SlotsLogic.SheetCount; i++)
                {
                    _tasks[i] = null;
                    _stage[i] = 0;
                }
            }
            else if (_loadedMask == AllSheetsMask && !_reloading)
            {
                return;
            }

            bool needAny = false;
            for (int i = 0; i < SlotsLogic.SheetCount; i++)
            {
                if (_stage[i] == 0 && _tasks[i] == null)
                {
                    needAny = true;
                    break;
                }
            }
            if (!needAny) return;

            var fetch = GetTextureFetcher();
            if (fetch == null) return;

            _batchMagicId = requestMagic;
            _language = language;
            _batchLanguage = language;
            for (int i = 0; i < SlotsLogic.SheetCount; i++)
            {
                if (_stage[i] != 0 || _tasks[i] != null) continue;
                string primary = SlotsLogic.TexturePath(requestMagic, i, language);
                string fallback = SlotsLogic.TexturePath(SlotsLogic.FallbackMagicId, i, 1);
                bool sameAsFallback = string.Equals(primary, fallback, StringComparison.Ordinal);
                _stage[i] = sameAsFallback ? (byte)2 : (byte)1;
                _tasks[i] = fetch.Request("runtime", primary, 0);
                _inFlight++;
            }
        }

        /// <summary>
        /// Clears terminal failure state between Slots sessions when nothing could be decoded, so the next battle
        /// retries instead of staying wedged on an earlier transient failure.
        /// </summary>
        internal void ResetFailedForRetry()
        {
            if (_atlas != null || _loadedMask != 0 || _inFlight > 0 || _reloading) return;
            _magicId = 0;
            _batchMagicId = 0;
            _language = -1;
            _batchLanguage = -1;
            _staging = null;
            _stagedMask = 0;
            for (int i = 0; i < SlotsLogic.SheetCount; i++)
                _stage[i] = 0;
        }

        /// <summary>
        /// Polls in-flight VBF decode tasks and packs/uploads newly decoded sheets on the main thread.
        /// Returns true on any call where the atlas texture changed. Zero-alloc no-op when nothing is in flight.
        /// </summary>
        internal bool Poll()
        {
            if (_inFlight <= 0) return false;
            bool updated = false;

            for (int i = 0; i < SlotsLogic.SheetCount; i++)
            {
                var task = _tasks[i];
                if (task == null || !task.IsCompleted) continue;

                _tasks[i] = null;
                _inFlight--;

                var r = task.IsCompletedSuccessfully ? task.Result : null;
                if (r != null && r.width > 0 && r.height > 0 && r.Pixels != null && r.Pixels.LongLength == 4L * r.width * r.height)
                {
                    if (_staging == null) _staging = new byte[AtlasWidth * AtlasHeight * 4];
                    PackSheet(_staging, i, r.Pixels, r.width, r.height);
                    _stagedMask |= (1 << i);
                    _stage[i] = 3;
                    updated = true;
                    continue;
                }

                if (_stage[i] == 1)
                {
                    var fetch = GetTextureFetcher();
                    if (fetch != null)
                    {
                        _stage[i] = 2;
                        _tasks[i] = fetch.Request("runtime", SlotsLogic.TexturePath(SlotsLogic.FallbackMagicId, i), 0);
                        _inFlight++;
                        continue;
                    }
                }

                _stage[i] = 3;
            }

            bool allDone = _stage[0] >= 3 && _stage[1] >= 3 && _stage[2] >= 3;
            bool finishedBatch = _inFlight <= 0 && allDone;

            if (!_reloading)
            {
                if (updated && _staging != null)
                {
                    if (_atlas == null)
                    {
                        _atlas = CreateAtlasTexture();
                        _ownsAtlas = true;
                        _atlasReadable = true;
                        HookQuitting();
                    }
                    _loadedMask = _stagedMask;
                    if (_atlasReadable)
                    {
                        _atlas.SetPixelData(_staging, 0);
                        _atlas.Apply(false, finishedBatch);
                        if (finishedBatch) _atlasReadable = false;
                    }
                    _version++;
                }

                if (finishedBatch)
                {
                    if (_atlas != null && _atlasReadable)
                    {
                        _atlas.Apply(false, true);
                        _atlasReadable = false;
                    }
                    _staging = null;
                }
            }
            else if (finishedBatch)
            {
                bool swapped = false;
                if (_staging != null && (_stagedMask == AllSheetsMask
                    || (_loadedMask < AllSheetsMask && CountBits(_stagedMask) > CountBits(_loadedMask))))
                {
                    var next = CreateAtlasTexture();
                    HookQuitting();
                    next.SetPixelData(_staging, 0);
                    next.Apply(false, true);
                    DestroyOwnedAtlas();
                    _atlas = next;
                    _ownsAtlas = true;
                    _atlasReadable = false;
                    _loadedMask = _stagedMask;
                    _version++;
                    swapped = true;
                }
                _staging = null;
                _stagedMask = 0;
                _reloading = false;
                updated = swapped;
            }
            else
            {
                // Still decoding replacement sheets; existing _atlas remains visible and unchanged.
                updated = false;
            }

            return updated;
        }

        /// <summary>EditMode tests: binds an external atlas without taking ownership (never destroyed by <see cref="Release"/>).</summary>
        internal void SetForTest(Texture2D? atlas)
        {
            Release();
            _atlas = atlas;
            _ownsAtlas = false;
            _atlasReadable = false;
            _loadedMask = atlas != null ? AllSheetsMask : 0;
            _stagedMask = _loadedMask;
            for (int i = 0; i < SlotsLogic.SheetCount; i++)
                _stage[i] = atlas != null ? (byte)3 : (byte)0;
            _version++;
        }

        /// <summary>EditMode tests: restores idle unloaded state.</summary>
        internal void ResetForTest() => Release();

        /// <summary>Releases any owned atlas texture and clears in-flight decode state.</summary>
        internal void Release()
        {
            if (_quittingHooked)
            {
                _quittingHooked = false;
                Application.quitting -= Release;
            }
            DestroyOwnedAtlas();
            _atlas = null;
            _ownsAtlas = false;
            _atlasReadable = false;
            _staging = null;
            _loadedMask = 0;
            _stagedMask = 0;
            _inFlight = 0;
            _magicId = 0;
            _batchMagicId = 0;
            _language = -1;
            _batchLanguage = -1;
            _reloading = false;
            for (int i = 0; i < SlotsLogic.SheetCount; i++)
            {
                _tasks[i] = null;
                _stage[i] = 0;
            }
            _version++;
        }

        public void Dispose() => Release();

        private static TextureFetcher? GetTextureFetcher()
        {
            var world = StateView3D.Instance;
            if (world == null) return null;
            var lib = world.Library;
            if (lib == null || !lib.Open) return null;
            return lib.TextureRequests;
        }

        private static Texture2D CreateAtlasTexture() =>
            new Texture2D(AtlasWidth, AtlasHeight, TextureFormat.RGBA32, false, false)
            {
                name = "FFXU slots atlas",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };

        private void HookQuitting()
        {
            if (_quittingHooked) return;
            _quittingHooked = true;
            Application.quitting += Release;
        }

        private void DestroyOwnedAtlas()
        {
            if (_atlas == null || !_ownsAtlas) return;
            if (Application.isPlaying) Object.Destroy(_atlas);
            else Object.DestroyImmediate(_atlas);
        }

        private static int LanguageGroup(int magicId)
        {
            switch (magicId)
            {
                case 565:
                case 644:
                    return 1;
                case 691:
                case 692:
                    return 2;
                case 693:
                case 694:
                    return 3;
                case 695:
                case 696:
                    return 4;
                case 697:
                case 698:
                    return 5;
                default:
                    return 5;
            }
        }

        internal static bool SameLanguageSheets(int a, int langA, int b, int langB) =>
            a > 0 && b > 0 && LanguageGroup(a) == LanguageGroup(b)
            && LocalizedAssets.UseChineseMagicTextures(a, langA) == LocalizedAssets.UseChineseMagicTextures(b, langB);

        private static int CountBits(int mask) =>
            (mask & 1) + ((mask >> 1) & 1) + ((mask >> 2) & 1);

        private static Rect[] BuildGlyphUvs()
        {
            var uvs = new Rect[GlyphSlots.Length];
            for (int i = 0; i < GlyphSlots.Length; i++)
            {
                var s = GlyphSlots[i];
                SheetOrigin(s.Sheet, out int slotX0, out int slotY0);
                int px0 = slotX0 + s.Col * GlyphWidth;
                int px1 = px0 + GlyphWidth;
                // D3D11 top half (d3dRow == 0) sits in the upper half of the bottom-up Unity slot (+64..+128);
                // D3D11 bottom half (d3dRow == 1) sits in the lower half (+0..+64).
                int py0 = slotY0 + (s.D3dRow == 0 ? GlyphHeight : 0);
                int py1 = py0 + GlyphHeight;
                float u0 = px0 / (float)AtlasWidth + InsetX;
                float u1 = px1 / (float)AtlasWidth - InsetX;
                float v0 = py0 / (float)AtlasHeight + InsetY;
                float v1 = py1 / (float)AtlasHeight - InsetY;
                uvs[i] = new Rect(u0, v0, u1 - u0, v1 - v0);
            }
            return uvs;
        }
    }
}
