using System;
using UnityEngine;

namespace Aether.Pipeline
{
    /// <summary>
    /// Pure C# zero-DLL texture decoder for Assetto Corsa KN5 embedded payloads.
    /// Decodes DDS (BC1/DXT1, BC2/DXT3, BC3/DXT5, BC4/ATI1, BC5/ATI2 normal maps,
    /// DX10 extended headers, and uncompressed RGBA/BGRA/RGB/L8) as well as PNG/JPG
    /// directly into Unity Texture2D / Color32 buffers with zero external executables.
    /// </summary>
    public static class AetherDdsDecoder
    {
        private const uint DDS_MAGIC = 0x20534444; // "DDS "
        private const uint FOURCC_DXT1 = 0x31545844;
        private const uint FOURCC_DXT3 = 0x33545844;
        private const uint FOURCC_DXT5 = 0x35545844;
        private const uint FOURCC_ATI1 = 0x31495441;
        private const uint FOURCC_BC4U = 0x55344342;
        private const uint FOURCC_ATI2 = 0x32495441;
        private const uint FOURCC_BC5U = 0x55354342;
        private const uint FOURCC_DX10 = 0x30315844;

        private const uint DDPF_FOURCC = 0x00000004;
        private const uint DDPF_RGB = 0x00000040;
        private const uint DDPF_LUMINANCE = 0x00020000;

        public static bool IsDds(byte[] data)
        {
            return data != null && data.Length >= 128 && BitConverter.ToUInt32(data, 0) == DDS_MAGIC;
        }

        public static bool IsPngOrJpg(byte[] data)
        {
            if (data == null || data.Length < 8) return false;
            // PNG: 89 50 4E 47
            if (data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47) return true;
            // JPEG: FF D8 FF
            if (data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF) return true;
            return false;
        }

        /// <summary>
        /// Decodes raw KN5 texture bytes (DDS, PNG, or JPG) into a Unity Texture2D (RGBA32).
        /// Always outputs Unity bottom-up row orientation so UVs align with Unity shaders.
        /// </summary>
        public static Texture2D DecodeToTexture2D(byte[] rawBytes, string debugName, bool isNormalMap, out string formatInfo, bool makeNoLongerReadable = false)
        {
            formatInfo = "Unknown";
            if (rawBytes == null || rawBytes.Length < 16)
                return null;

            if (IsPngOrJpg(rawBytes))
            {
                formatInfo = rawBytes[0] == 0x89 ? "PNG" : "JPEG";
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true, linear: isNormalMap);
                tex.name = debugName;
                if (tex.LoadImage(rawBytes, markNonReadable: makeNoLongerReadable))
                    return tex;
                UnityEngine.Object.DestroyImmediate(tex);
                return null;
            }

            if (IsDds(rawBytes))
            {
                return DecodeDds(rawBytes, debugName, isNormalMap, makeNoLongerReadable, out formatInfo);
            }

            // Fallback: try Unity ImageConversion anyway (e.g. BMP/EXR)
            Texture2D fallback = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true, linear: isNormalMap);
            fallback.name = debugName;
            if (fallback.LoadImage(rawBytes, markNonReadable: makeNoLongerReadable))
            {
                formatInfo = "ImageConversion";
                return fallback;
            }
            UnityEngine.Object.DestroyImmediate(fallback);
            return null;
        }

        private static Texture2D DecodeDds(byte[] data, string debugName, bool isNormalMap, bool makeNoLongerReadable, out string formatInfo)
        {
            formatInfo = "DDS";
            if (data.Length < 128) return null;
            uint ddsFlags = BitConverter.ToUInt32(data, 8);
            int height = BitConverter.ToInt32(data, 12);
            int width = BitConverter.ToInt32(data, 16);
            uint pitchOrLinear = BitConverter.ToUInt32(data, 20);
            if (width <= 0 || height <= 0 || width > 4096 || height > 4096)
                return null;

            uint pfFlags = BitConverter.ToUInt32(data, 80);
            uint fourCC = BitConverter.ToUInt32(data, 84);
            uint rgbBitCount = BitConverter.ToUInt32(data, 88);
            uint rMask = BitConverter.ToUInt32(data, 92);
            uint gMask = BitConverter.ToUInt32(data, 96);
            uint bMask = BitConverter.ToUInt32(data, 100);
            uint aMask = BitConverter.ToUInt32(data, 104);

            int dataOffset = 128;
            uint dxgiFormat = 0;

            if ((pfFlags & DDPF_FOURCC) != 0 && fourCC == FOURCC_DX10)
            {
                if (data.Length < 148) return null;
                dxgiFormat = BitConverter.ToUInt32(data, 128);
                dataOffset = 148;
            }

            bool isLinear = isNormalMap ||
                            dxgiFormat == 28 || dxgiFormat == 71 || dxgiFormat == 74 ||
                            dxgiFormat == 77 || dxgiFormat == 80 || dxgiFormat == 83 || dxgiFormat == 87;

            int rowPitch = ((ddsFlags & 0x8u) != 0 && pitchOrLinear > 0) ? (int)pitchOrLinear : 0;
            int bw = (width + 3) >> 2;
            int bh = (height + 3) >> 2;
            long avail = data.Length - dataOffset;

            Color32[] pixels = new Color32[width * height];
            bool decoded = false;

            if ((pfFlags & DDPF_FOURCC) != 0)
            {
                if (fourCC == FOURCC_DXT1 || dxgiFormat == 71 || dxgiFormat == 72)
                {
                    if (avail < (long)bw * bh * 8L) { Debug.LogError($"[AetherDdsDecoder] Truncated BC1 '{debugName}'."); return null; }
                    formatInfo = "DDS/BC1(DXT1)";
                    DecodeBc1(data, dataOffset, width, height, pixels);
                    decoded = true;
                }
                else if (fourCC == FOURCC_DXT3 || dxgiFormat == 74 || dxgiFormat == 75)
                {
                    if (avail < (long)bw * bh * 16L) { Debug.LogError($"[AetherDdsDecoder] Truncated BC2 '{debugName}'."); return null; }
                    formatInfo = "DDS/BC2(DXT3)";
                    DecodeBc2(data, dataOffset, width, height, pixels);
                    decoded = true;
                }
                else if (fourCC == FOURCC_DXT5 || dxgiFormat == 77 || dxgiFormat == 78)
                {
                    if (avail < (long)bw * bh * 16L) { Debug.LogError($"[AetherDdsDecoder] Truncated BC3 '{debugName}'."); return null; }
                    formatInfo = "DDS/BC3(DXT5)";
                    DecodeBc3(data, dataOffset, width, height, pixels);
                    decoded = true;
                }
                else if (fourCC == FOURCC_ATI1 || fourCC == FOURCC_BC4U || dxgiFormat == 80)
                {
                    if (avail < (long)bw * bh * 8L) { Debug.LogError($"[AetherDdsDecoder] Truncated BC4 '{debugName}'."); return null; }
                    formatInfo = "DDS/BC4(ATI1)";
                    DecodeBc4(data, dataOffset, width, height, pixels);
                    decoded = true;
                }
                else if (fourCC == FOURCC_ATI2 || fourCC == FOURCC_BC5U || dxgiFormat == 83)
                {
                    if (avail < (long)bw * bh * 16L) { Debug.LogError($"[AetherDdsDecoder] Truncated BC5 '{debugName}'."); return null; }
                    formatInfo = "DDS/BC5(ATI2)";
                    DecodeBc5(data, dataOffset, width, height, pixels, isNormalMap);
                    decoded = true;
                }
                else if (dxgiFormat == 28 || dxgiFormat == 29) // R8G8B8A8_UNORM(_SRGB)
                {
                    formatInfo = "DDS/DX10_RGBA8";
                    DecodeUncompressed(data, dataOffset, width, height, 32, rowPitch, 0x000000FF, 0x0000FF00, 0x00FF0000, 0xFF000000, false, pixels);
                    decoded = true;
                }
                else if (dxgiFormat == 87 || dxgiFormat == 91) // B8G8R8A8_UNORM(_SRGB)
                {
                    formatInfo = "DDS/DX10_BGRA8";
                    DecodeUncompressed(data, dataOffset, width, height, 32, rowPitch, 0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000, false, pixels);
                    decoded = true;
                }
            }
            else if ((pfFlags & DDPF_RGB) != 0 || (pfFlags & DDPF_LUMINANCE) != 0 || (pfFlags & 0x2u) != 0)
            {
                bool isAlphaOnly = (pfFlags & 0x2u) != 0 && (pfFlags & (DDPF_RGB | DDPF_LUMINANCE)) == 0;
                formatInfo = isAlphaOnly ? $"DDS/Alpha_{rgbBitCount}bit" : $"DDS/Uncompressed_{rgbBitCount}bit";
                DecodeUncompressed(data, dataOffset, width, height, rgbBitCount, rowPitch, rMask, gMask, bMask, aMask, isAlphaOnly, pixels);
                decoded = true;
            }

            if (!decoded)
            {
                formatInfo = $"DDS/Unsupported(FourCC=0x{fourCC:X8},DXGI={dxgiFormat})";
                Debug.LogWarning($"[AetherDdsDecoder] Unsupported DDS '{debugName}': {formatInfo}");
                return null;
            }

            // Flip Y so DDS top-down image becomes Unity bottom-up Texture2D
            FlipVerticalInPlace(pixels, width, height);

            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: true, linear: isLinear);
            tex.name = debugName;
            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: makeNoLongerReadable);
            return tex;
        }

        private static void FlipVerticalInPlace(Color32[] pixels, int w, int h)
        {
            int half = h >> 1;
            for (int y = 0; y < half; y++)
            {
                int rowA = y * w;
                int rowB = (h - 1 - y) * w;
                for (int x = 0; x < w; x++)
                {
                    Color32 tmp = pixels[rowA + x];
                    pixels[rowA + x] = pixels[rowB + x];
                    pixels[rowB + x] = tmp;
                }
            }
        }

        private static void DecodeRgb565(ushort c, out byte r, out byte g, out byte b)
        {
            int r5 = (c >> 11) & 31;
            int g6 = (c >> 5) & 63;
            int b5 = c & 31;
            r = (byte)((r5 << 3) | (r5 >> 2));
            g = (byte)((g6 << 2) | (g6 >> 4));
            b = (byte)((b5 << 3) | (b5 >> 2));
        }

        private static void DecodeBc1(byte[] data, int offset, int width, int height, Color32[] dst)
        {
            int bw = (width + 3) >> 2;
            int bh = (height + 3) >> 2;
            Color32[] pal = new Color32[4];

            int pos = offset;
            for (int by = 0; by < bh; by++)
            {
                for (int bx = 0; bx < bw; bx++)
                {
                    if (pos + 8 > data.Length) return;
                    ushort c0 = (ushort)(data[pos] | (data[pos + 1] << 8));
                    ushort c1 = (ushort)(data[pos + 2] | (data[pos + 3] << 8));
                    uint bits = BitConverter.ToUInt32(data, pos + 4);
                    pos += 8;

                    DecodeRgb565(c0, out byte r0, out byte g0, out byte b0);
                    DecodeRgb565(c1, out byte r1, out byte g1, out byte b1);
                    pal[0] = new Color32(r0, g0, b0, 255);
                    pal[1] = new Color32(r1, g1, b1, 255);

                    if (c0 > c1)
                    {
                        pal[2] = new Color32((byte)((2 * r0 + r1) / 3), (byte)((2 * g0 + g1) / 3), (byte)((2 * b0 + b1) / 3), 255);
                        pal[3] = new Color32((byte)((r0 + 2 * r1) / 3), (byte)((g0 + 2 * g1) / 3), (byte)((b0 + 2 * b1) / 3), 255);
                    }
                    else
                    {
                        pal[2] = new Color32((byte)((r0 + r1) >> 1), (byte)((g0 + g1) >> 1), (byte)((b0 + b1) >> 1), 255);
                        pal[3] = new Color32(0, 0, 0, 0);
                    }

                    for (int py = 0; py < 4; py++)
                    {
                        int y = (by << 2) + py;
                        if (y >= height) break;
                        for (int px = 0; px < 4; px++)
                        {
                            int x = (bx << 2) + px;
                            int idx = (int)((bits >> (((py << 2) + px) << 1)) & 3u);
                            if (x < width) dst[y * width + x] = pal[idx];
                        }
                    }
                }
            }
        }

        private static void DecodeBc2(byte[] data, int offset, int width, int height, Color32[] dst)
        {
            int bw = (width + 3) >> 2;
            int bh = (height + 3) >> 2;
            Color32[] pal = new Color32[4];

            int pos = offset;
            for (int by = 0; by < bh; by++)
            {
                for (int bx = 0; bx < bw; bx++)
                {
                    if (pos + 16 > data.Length) return;
                    ulong alphaBits = BitConverter.ToUInt64(data, pos);
                    ushort c0 = (ushort)(data[pos + 8] | (data[pos + 9] << 8));
                    ushort c1 = (ushort)(data[pos + 10] | (data[pos + 11] << 8));
                    uint bits = BitConverter.ToUInt32(data, pos + 12);
                    pos += 16;

                    DecodeRgb565(c0, out byte r0, out byte g0, out byte b0);
                    DecodeRgb565(c1, out byte r1, out byte g1, out byte b1);
                    pal[0] = new Color32(r0, g0, b0, 255);
                    pal[1] = new Color32(r1, g1, b1, 255);
                    pal[2] = new Color32((byte)((2 * r0 + r1) / 3), (byte)((2 * g0 + g1) / 3), (byte)((2 * b0 + b1) / 3), 255);
                    pal[3] = new Color32((byte)((r0 + 2 * r1) / 3), (byte)((g0 + 2 * g1) / 3), (byte)((b0 + 2 * b1) / 3), 255);

                    for (int py = 0; py < 4; py++)
                    {
                        int y = (by << 2) + py;
                        if (y >= height) break;
                        for (int px = 0; px < 4; px++)
                        {
                            int x = (bx << 2) + px;
                            int pIdx = (py << 2) + px;
                            int cIdx = (int)((bits >> (pIdx << 1)) & 3u);
                            int a4 = (int)((alphaBits >> (pIdx << 2)) & 0xFu);
                            byte a8 = (byte)((a4 << 4) | a4);
                            if (x < width)
                            {
                                Color32 col = pal[cIdx];
                                col.a = a8;
                                dst[y * width + x] = col;
                            }
                        }
                    }
                }
            }
        }

        private static void DecodeAlphaBlock(byte[] data, int pos, byte[] out16, byte[] lutScratch)
        {
            byte a0 = data[pos];
            byte a1 = data[pos + 1];
            lutScratch[0] = a0;
            lutScratch[1] = a1;
            if (a0 > a1)
            {
                lutScratch[2] = (byte)((6 * a0 + 1 * a1) / 7);
                lutScratch[3] = (byte)((5 * a0 + 2 * a1) / 7);
                lutScratch[4] = (byte)((4 * a0 + 3 * a1) / 7);
                lutScratch[5] = (byte)((3 * a0 + 4 * a1) / 7);
                lutScratch[6] = (byte)((2 * a0 + 5 * a1) / 7);
                lutScratch[7] = (byte)((1 * a0 + 6 * a1) / 7);
            }
            else
            {
                lutScratch[2] = (byte)((4 * a0 + 1 * a1) / 5);
                lutScratch[3] = (byte)((3 * a0 + 2 * a1) / 5);
                lutScratch[4] = (byte)((2 * a0 + 3 * a1) / 5);
                lutScratch[5] = (byte)((1 * a0 + 4 * a1) / 5);
                lutScratch[6] = 0;
                lutScratch[7] = 255;
            }

            ulong bits =
                ((ulong)data[pos + 2]) |
                ((ulong)data[pos + 3] << 8) |
                ((ulong)data[pos + 4] << 16) |
                ((ulong)data[pos + 5] << 24) |
                ((ulong)data[pos + 6] << 32) |
                ((ulong)data[pos + 7] << 40);

            for (int i = 0; i < 16; i++)
                out16[i] = lutScratch[(bits >> (i * 3)) & 7u];
        }

        private static void DecodeBc3(byte[] data, int offset, int width, int height, Color32[] dst)
        {
            int bw = (width + 3) >> 2;
            int bh = (height + 3) >> 2;
            Color32[] pal = new Color32[4];
            byte[] alpha = new byte[16];
            byte[] lutScratch = new byte[8];

            int pos = offset;
            for (int by = 0; by < bh; by++)
            {
                for (int bx = 0; bx < bw; bx++)
                {
                    if (pos + 16 > data.Length) return;
                    DecodeAlphaBlock(data, pos, alpha, lutScratch);
                    ushort c0 = (ushort)(data[pos + 8] | (data[pos + 9] << 8));
                    ushort c1 = (ushort)(data[pos + 10] | (data[pos + 11] << 8));
                    uint bits = BitConverter.ToUInt32(data, pos + 12);
                    pos += 16;

                    DecodeRgb565(c0, out byte r0, out byte g0, out byte b0);
                    DecodeRgb565(c1, out byte r1, out byte g1, out byte b1);
                    pal[0] = new Color32(r0, g0, b0, 255);
                    pal[1] = new Color32(r1, g1, b1, 255);
                    pal[2] = new Color32((byte)((2 * r0 + r1) / 3), (byte)((2 * g0 + g1) / 3), (byte)((2 * b0 + b1) / 3), 255);
                    pal[3] = new Color32((byte)((r0 + 2 * r1) / 3), (byte)((g0 + 2 * g1) / 3), (byte)((b0 + 2 * b1) / 3), 255);

                    for (int py = 0; py < 4; py++)
                    {
                        int y = (by << 2) + py;
                        if (y >= height) break;
                        for (int px = 0; px < 4; px++)
                        {
                            int x = (bx << 2) + px;
                            int pIdx = (py << 2) + px;
                            int cIdx = (int)((bits >> (pIdx << 1)) & 3u);
                            if (x < width)
                            {
                                Color32 col = pal[cIdx];
                                col.a = alpha[pIdx];
                                dst[y * width + x] = col;
                            }
                        }
                    }
                }
            }
        }

        private static void DecodeBc4(byte[] data, int offset, int width, int height, Color32[] dst)
        {
            int bw = (width + 3) >> 2;
            int bh = (height + 3) >> 2;
            byte[] rBlock = new byte[16];
            byte[] lutScratch = new byte[8];
            int pos = offset;
            for (int by = 0; by < bh; by++)
            {
                for (int bx = 0; bx < bw; bx++)
                {
                    if (pos + 8 > data.Length) return;
                    DecodeAlphaBlock(data, pos, rBlock, lutScratch);
                    pos += 8;
                    for (int py = 0; py < 4; py++)
                    {
                        int y = (by << 2) + py;
                        if (y >= height) break;
                        for (int px = 0; px < 4; px++)
                        {
                            int x = (bx << 2) + px;
                            byte v = rBlock[(py << 2) + px];
                            if (x < width) dst[y * width + x] = new Color32(v, v, v, 255);
                        }
                    }
                }
            }
        }

        private static void DecodeBc5(byte[] data, int offset, int width, int height, Color32[] dst, bool reconstructNormalZ)
        {
            int bw = (width + 3) >> 2;
            int bh = (height + 3) >> 2;
            byte[] rBlock = new byte[16];
            byte[] gBlock = new byte[16];
            byte[] lutScratch = new byte[8];
            int pos = offset;
            for (int by = 0; by < bh; by++)
            {
                for (int bx = 0; bx < bw; bx++)
                {
                    if (pos + 16 > data.Length) return;
                    DecodeAlphaBlock(data, pos, rBlock, lutScratch);
                    DecodeAlphaBlock(data, pos + 8, gBlock, lutScratch);
                    pos += 16;
                    for (int py = 0; py < 4; py++)
                    {
                        int y = (by << 2) + py;
                        if (y >= height) break;
                        for (int px = 0; px < 4; px++)
                        {
                            int x = (bx << 2) + px;
                            int pIdx = (py << 2) + px;
                            byte r = rBlock[pIdx];
                            byte g = gBlock[pIdx];
                            byte b = 255;
                            if (reconstructNormalZ)
                            {
                                float nx = (r / 255f) * 2f - 1f;
                                float ny = (g / 255f) * 2f - 1f;
                                float nz = Mathf.Sqrt(Mathf.Max(0f, 1f - nx * nx - ny * ny));
                                b = (byte)Mathf.Clamp(Mathf.RoundToInt((nz * 0.5f + 0.5f) * 255f), 0, 255);
                            }
                            if (x < width) dst[y * width + x] = new Color32(r, g, b, 255);
                        }
                    }
                }
            }
        }

        private static void DecodeUncompressed(byte[] data, int offset, int width, int height, uint bpp, int rowPitch, uint rMask, uint gMask, uint bMask, uint aMask, bool isAlphaOnly, Color32[] dst)
        {
            int bytesPerPixel = Math.Max(1, (int)(bpp / 8));
            int stride = rowPitch > 0 ? Math.Max(rowPitch, width * bytesPerPixel) : width * bytesPerPixel;
            int rShift = TrailingZeros(rMask);
            int gShift = TrailingZeros(gMask);
            int bShift = TrailingZeros(bMask);
            int aShift = TrailingZeros(aMask);
            uint rMax = rMask != 0 ? (rMask >> rShift) : 0u;
            uint gMax = gMask != 0 ? (gMask >> gShift) : 0u;
            uint bMax = bMask != 0 ? (bMask >> bShift) : 0u;
            uint aMax = aMask != 0 ? (aMask >> aShift) : 0u;

            for (int y = 0; y < height; y++)
            {
                int rowPos = offset + y * stride;
                int rowDst = y * width;
                for (int x = 0; x < width; x++)
                {
                    int pos = rowPos + x * bytesPerPixel;
                    if (pos + bytesPerPixel > data.Length) return;
                    uint px = 0;
                    for (int k = 0; k < bytesPerPixel; k++)
                        px |= (uint)data[pos + k] << (k * 8);

                    if (isAlphaOnly)
                    {
                        byte aOnly = aMax > 0 ? RescaleChannel((px & aMask) >> aShift, aMax) : (byte)(px & 0xFF);
                        dst[rowDst + x] = new Color32(255, 255, 255, aOnly);
                    }
                    else if (bytesPerPixel == 1)
                    {
                        byte l = (byte)(px & 0xFF);
                        dst[rowDst + x] = new Color32(l, l, l, 255);
                    }
                    else
                    {
                        byte r = rMax > 0 ? RescaleChannel((px & rMask) >> rShift, rMax) : (byte)0;
                        byte g = gMax > 0 ? RescaleChannel((px & gMask) >> gShift, gMax) : r;
                        byte b = bMax > 0 ? RescaleChannel((px & bMask) >> bShift, bMax) : r;
                        byte a = aMax > 0 ? RescaleChannel((px & aMask) >> aShift, aMax) : (byte)255;
                        dst[rowDst + x] = new Color32(r, g, b, a);
                    }
                }
            }
        }

        private static byte RescaleChannel(uint value, uint maxVal)
        {
            if (maxVal == 255u) return (byte)value;
            return (byte)(((ulong)value * 255UL + (maxVal >> 1)) / maxVal);
        }

        private static int TrailingZeros(uint mask)
        {
            if (mask == 0) return 0;
            int c = 0;
            while ((mask & 1u) == 0u) { mask >>= 1; c++; }
            return c;
        }
    }
}
