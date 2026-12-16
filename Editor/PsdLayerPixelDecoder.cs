#if UNITY_EDITOR
using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

namespace AnimationHelper
{
    /// <summary>
    /// Decodes PSD layer channel data (Raw / RLE / ZIP) to RGBA — Unity PSD Importer not required.
    /// </summary>
    internal static class PsdLayerPixelDecoder
    {
        /// <summary>
        /// Short merged hint for failed layers in the last <see cref="DecodeAllLayers"/> call.
        /// Reasons from layers with pixel area (width×height &gt; 0) are prioritized; if only 0×0 dividers exist, their reason is used.
        /// </summary>
        internal static string LastFirstLayerDecodeHint { get; private set; }

        /// <summary>True if w, h and bpp are positive and w * bpp and w * h * bpp both fit in int (no overflow); otherwise the byte[] buffer cannot be allocated.</summary>
        private static bool TryComputePlaneByteCount(int w, int h, int bpp, out int byteCount)
        {
            byteCount = 0;
            if (w <= 0 || h <= 0 || bpp <= 0)
            {
                return false;
            }

            var rowBytes = (long)w * bpp;
            if (rowBytes > int.MaxValue)
            {
                return false;
            }

            var total = rowBytes * h;
            if (total > int.MaxValue || total <= 0)
            {
                return false;
            }

            byteCount = (int)total;
            return true;
        }

        internal static byte[][] DecodeAllLayers(
            BinaryReader br,
            System.Collections.Generic.List<PsdLayerHierarchyReader.LayerRecord> bottomToTop,
            int depthBits,
            int colorMode,
            long layerSectionEnd,
            ushort psdFileVersion)
        {
            LastFirstLayerDecodeHint = null;
            var n = bottomToTop.Count;
            var result = new byte[n][];
            var havePriorityHint = false;
            var haveFallbackHint = false;

            for (var li = 0; li < n; li++)
            {
                var rec = bottomToTop[li];
                var wB = Math.Abs(rec.Right - rec.Left);
                var hB = Math.Abs(rec.Bottom - rec.Top);
                var hasPixelBounds = wB > 0 && hB > 0;

                result[li] = DecodeSingleLayer(br, rec, depthBits, colorMode, layerSectionEnd, psdFileVersion, out var failHint);

                if (string.IsNullOrEmpty(failHint))
                {
                    continue;
                }

                var line = $"Layer #{li} (file order bottom-to-top): {failHint}";
                if (hasPixelBounds)
                {
                    if (!havePriorityHint)
                    {
                        LastFirstLayerDecodeHint = line;
                        havePriorityHint = true;
                    }
                }
                else if (!havePriorityHint && !haveFallbackHint)
                {
                    LastFirstLayerDecodeHint = line;
                    haveFallbackHint = true;
                }
            }

            return result;
        }

        /// <summary>
        /// Layer rectangle (Top/Bottom) may not match actual channel pixel size; mask (-2/-3) can differ.
        /// Color/alpha channels (except mask) must share one plane length; derives common height and byte count.
        /// </summary>
        private static bool TryUnifyColorChannelPlaneLength(
            PsdLayerHierarchyReader.LayerRecord rec,
            int w,
            int bpp,
            byte[][] decoded,
            int hFromBounds,
            out int hEffective,
            out int planeBytes)
        {
            hEffective = hFromBounds;
            planeBytes = 0;
            if (!TryComputePlaneByteCount(w, hFromBounds, bpp, out var expectedBytes))
            {
                return false;
            }

            int? unifiedLen = null;
            for (var ci = 0; ci < rec.ChannelCount; ci++)
            {
                var id = rec.ChannelIds[ci];
                if (id == -2 || id == -3)
                {
                    continue;
                }

                var p = decoded[ci];
                if (p == null)
                {
                    continue;
                }

                if (unifiedLen == null)
                {
                    unifiedLen = p.Length;
                }
                else if (p.Length != unifiedLen.Value)
                {
                    return false;
                }
            }

            if (unifiedLen == null)
            {
                return false;
            }

            var l = unifiedLen.Value;
            if (l == expectedBytes)
            {
                planeBytes = l;
                hEffective = hFromBounds;
                return true;
            }

            if (w <= 0 || bpp <= 0 || l % (w * bpp) != 0)
            {
                return false;
            }

            var hAlt = l / (w * bpp);
            if (hAlt <= 0)
            {
                return false;
            }

            planeBytes = l;
            hEffective = hAlt;
            return true;
        }

        private static string DescribeUnifyFailure(
            PsdLayerHierarchyReader.LayerRecord rec,
            int w,
            int bpp,
            byte[][] decoded,
            int hFromBounds,
            byte[][] rawChunks)
        {
            if (!TryComputePlaneByteCount(w, hFromBounds, bpp, out var expectedBytes))
            {
                return "Could not compute expected plane size (size overflow).";
            }

            var nonMaskWithData = 0;
            int? unifiedLen = null;
            var lengthMismatch = false;

            for (var ci = 0; ci < rec.ChannelCount; ci++)
            {
                var id = rec.ChannelIds[ci];
                if (id == -2 || id == -3)
                {
                    continue;
                }

                var p = decoded[ci];
                if (p == null)
                {
                    continue;
                }

                nonMaskWithData++;
                if (unifiedLen == null)
                {
                    unifiedLen = p.Length;
                }
                else if (p.Length != unifiedLen.Value)
                {
                    lengthMismatch = true;
                }
            }

            if (nonMaskWithData == 0)
            {
                var baseMsg =
                    "No non-mask channels or all color/alpha channels failed to decode (compression/read).";
                if (rawChunks == null || rawChunks.Length != rec.ChannelCount)
                {
                    return baseMsg;
                }

                var sb = new StringBuilder(baseMsg);
                sb.Append(" Channels: ");
                var max = Math.Min((int)rec.ChannelCount, 12);
                for (var ci = 0; ci < max; ci++)
                {
                    var id = rec.ChannelIds[ci];
                    var ch = rawChunks[ci];
                    var blobLen = ch == null ? 0 : ch.Length;
                    string compHex;
                    if (blobLen >= 2)
                    {
                        compHex = $"{ch[0]:X2}{ch[1]:X2}";
                    }
                    else
                    {
                        compHex = blobLen == 0 ? "∅" : $"{ch[0]:X2}?";
                    }

                    var outLen = decoded != null && ci < decoded.Length && decoded[ci] != null
                        ? decoded[ci].Length.ToString()
                        : "—";

                    if (ci > 0)
                    {
                        sb.Append("; ");
                    }

                    sb.Append("id=").Append(id).Append(" blob=").Append(blobLen).Append(" comp=0x")
                        .Append(compHex).Append(" out=").Append(outLen);
                }

                if (rec.ChannelCount > max)
                {
                    sb.Append(" …");
                }

                var full = sb.ToString();
                return full.Length <= 900 ? full : full.Substring(0, 900) + "…";
            }

            if (lengthMismatch)
            {
                return "Color/alpha channel plane byte lengths do not match.";
            }

            var l = unifiedLen ?? 0;
            if (l == expectedBytes)
            {
                return "Plane merge: unexpected state.";
            }

            if (w <= 0 || bpp <= 0 || l % (w * bpp) != 0)
            {
                return $"Decoded plane ({l} bytes) does not align to rows for layer bounds ({w}×{hFromBounds}).";
            }

            return "Layer bounds (w×h) do not match decoded channel data size.";
        }

        private static byte[] DecodeSingleLayer(
            BinaryReader br,
            PsdLayerHierarchyReader.LayerRecord rec,
            int depthBits,
            int colorMode,
            long layerSectionEnd,
            ushort psdFileVersion,
            out string failureHint)
        {
            failureHint = null;

            if (rec.ChannelCount == 0 || rec.ChannelIds == null || rec.ChannelLengths == null)
            {
                failureHint = "No channels in layer record (ChannelCount=0).";
                return null;
            }

            var w = Math.Abs(rec.Right - rec.Left);
            var h = Math.Abs(rec.Bottom - rec.Top);
            if (w <= 0 || h <= 0)
            {
                for (var c = 0; c < rec.ChannelCount; c++)
                {
                    br.BaseStream.Seek((long)rec.ChannelLengths[c], SeekOrigin.Current);
                }

                failureHint = "Layer size is zero (width or height); may be a group divider or empty layer.";
                return null;
            }

            if (colorMode != 3 && colorMode != 1)
            {
                for (var c = 0; c < rec.ChannelCount; c++)
                {
                    br.BaseStream.Seek((long)rec.ChannelLengths[c], SeekOrigin.Current);
                }

                failureHint = "Color mode not supported by this reader (RGB or Grayscale only).";
                return null;
            }

            if (depthBits != 8 && depthBits != 16)
            {
                for (var c = 0; c < rec.ChannelCount; c++)
                {
                    br.BaseStream.Seek((long)rec.ChannelLengths[c], SeekOrigin.Current);
                }

                failureHint = "Bit depth is not 8 or 16.";
                return null;
            }

            var bpp = depthBits / 8;
            if (!TryComputePlaneByteCount(w, h, bpp, out var planeSize))
            {
                for (var c = 0; c < rec.ChannelCount; c++)
                {
                    br.BaseStream.Seek((long)rec.ChannelLengths[c], SeekOrigin.Current);
                }

                failureHint = "Layer too large (plane byte overflow).";
                return null;
            }

            var rawChunks = new byte[rec.ChannelCount][];
            for (var ci = 0; ci < rec.ChannelCount; ci++)
            {
                var totalLen = rec.ChannelLengths[ci];
                if (totalLen == 0)
                {
                    rawChunks[ci] = Array.Empty<byte>();
                    continue;
                }

                if (totalLen < 2)
                {
                    TryConsumeChannelBytes(br, totalLen, layerSectionEnd);
                    rawChunks[ci] = Array.Empty<byte>();
                    continue;
                }

                if (totalLen > int.MaxValue)
                {
                    if (!TryConsumeChannelBytes(br, totalLen, layerSectionEnd))
                    {
                        failureHint = "Channel data extends past end of file (read misalignment or corrupt PSD).";
                        return null;
                    }

                    rawChunks[ci] = Array.Empty<byte>();
                    continue;
                }

                var n = (int)totalLen;
                var pos = br.BaseStream.Position;
                if (pos + n > layerSectionEnd)
                {
                    if (!TryConsumeChannelBytes(br, totalLen, layerSectionEnd))
                    {
                        failureHint = "Channel data exceeds layer section boundary (misaligned or incompatible PSD).";
                        return null;
                    }

                    rawChunks[ci] = Array.Empty<byte>();
                    continue;
                }

                var chunk = br.ReadBytes(n);
                if (chunk.Length != n)
                {
                    if (!TryConsumeChannelBytes(br, (ulong)(n - chunk.Length), layerSectionEnd))
                    {
                        failureHint = "Channel data read incomplete (truncated file or boundary error).";
                        return null;
                    }

                    rawChunks[ci] = Array.Empty<byte>();
                    continue;
                }

                rawChunks[ci] = chunk;
            }

            var decoded = new byte[rec.ChannelCount][];
            for (var ci = 0; ci < rec.ChannelCount; ci++)
            {
                var chunk = rawChunks[ci];
                if (chunk.Length < 2)
                {
                    decoded[ci] = null;
                    continue;
                }

                var payload = new byte[chunk.Length - 2];
                if (payload.Length > 0)
                {
                    Buffer.BlockCopy(chunk, 2, payload, 0, payload.Length);
                }

                var compressionBe = (ushort)((chunk[0] << 8) | chunk[1]);
                var compressionLe = (ushort)(chunk[0] | (chunk[1] << 8));
                var plane = DecodeChannelPlaneRobust(
                    payload,
                    compressionBe,
                    compressionLe,
                    w,
                    h,
                    depthBits,
                    psdFileVersion,
                    planeSize,
                    bpp);
                decoded[ci] = plane;
            }

            if (!TryUnifyColorChannelPlaneLength(rec, w, bpp, decoded, h, out var hEffective, out var planeBytes))
            {
                failureHint = DescribeUnifyFailure(rec, w, bpp, decoded, h, rawChunks);
                return null;
            }

            var r = new byte[planeBytes];
            var g = new byte[planeBytes];
            var b = new byte[planeBytes];
            var a = new byte[planeBytes];
            var hasR = false;
            var hasG = false;
            var hasB = false;
            var hasA = false;
            for (var i = 0; i < planeBytes; i++)
            {
                a[i] = 255;
            }

            for (var ci = 0; ci < rec.ChannelCount; ci++)
            {
                var plane = decoded[ci];
                if (plane == null || plane.Length != planeBytes)
                {
                    continue;
                }

                var id = rec.ChannelIds[ci];
                // -1 / 0xFFFF: transparency; some files write fourth channel as ID 3 in RGB mode.
                if (id == -1 || id == unchecked((short)0xffff) || (colorMode == 3 && id == 3))
                {
                    Buffer.BlockCopy(plane, 0, a, 0, planeBytes);
                    hasA = true;
                }
                else
                {
                    switch (id)
                    {
                        case 0:
                            Buffer.BlockCopy(plane, 0, r, 0, planeBytes);
                            hasR = true;
                            break;
                        case 1:
                            Buffer.BlockCopy(plane, 0, g, 0, planeBytes);
                            hasG = true;
                            break;
                        case 2:
                            Buffer.BlockCopy(plane, 0, b, 0, planeBytes);
                            hasB = true;
                            break;
                    }
                }
            }

            // User/vector mask (-2, -3) not at layer size; if IDs do not match or non-standard export IDs:
            // treat first valid color planes in file order as R,G,B (and 4th → A).
            if (colorMode == 1 && !hasR)
            {
                for (var ci = 0; ci < rec.ChannelCount; ci++)
                {
                    var id = rec.ChannelIds[ci];
                    if (id == -2 || id == -3)
                    {
                        continue;
                    }

                    var plane = decoded[ci];
                    if (plane == null || plane.Length != planeBytes)
                    {
                        continue;
                    }

                    Buffer.BlockCopy(plane, 0, r, 0, planeBytes);
                    hasR = true;
                    break;
                }
            }

            if (colorMode == 3 && !hasR && !hasG && !hasB)
            {
                var slot = 0;
                for (var ci = 0; ci < rec.ChannelCount; ci++)
                {
                    var id = rec.ChannelIds[ci];
                    if (id == -2 || id == -3)
                    {
                        continue;
                    }

                    var plane = decoded[ci];
                    if (plane == null || plane.Length != planeBytes)
                    {
                        continue;
                    }

                    if (slot == 0)
                    {
                        Buffer.BlockCopy(plane, 0, r, 0, planeBytes);
                        hasR = true;
                    }
                    else if (slot == 1)
                    {
                        Buffer.BlockCopy(plane, 0, g, 0, planeBytes);
                        hasG = true;
                    }
                    else if (slot == 2)
                    {
                        Buffer.BlockCopy(plane, 0, b, 0, planeBytes);
                        hasB = true;
                    }
                    else if (slot == 3 && !hasA)
                    {
                        Buffer.BlockCopy(plane, 0, a, 0, planeBytes);
                        hasA = true;
                        break;
                    }
                    else
                    {
                        break;
                    }

                    slot++;
                    if (slot >= 4)
                    {
                        break;
                    }
                }
            }

            if (colorMode == 1)
            {
                var grayRgba = GrayscaleToRgbaFlipped(w, hEffective, depthBits, r, a, hasA);
                if (grayRgba == null)
                {
                    failureHint = "Could not convert grayscale layer to RGBA (output size).";
                }

                return grayRgba;
            }

            if (!hasR && !hasG && !hasB)
            {
                if (hasA)
                {
                    var alphaRgba = AlphaOnlyToRgbaFlipped(w, hEffective, depthBits, a);
                    if (alphaRgba == null)
                    {
                        failureHint = "Could not convert alpha-only channel to RGBA (output size).";
                    }

                    return alphaRgba;
                }

                failureHint =
                    "No color plane: channel IDs did not match 0/1/2 and fallback order could not fill (mask-only or unknown IDs).";
                return null;
            }

            var rgbRgba = InterleaveRgbToRgbaFlipped(w, hEffective, depthBits, r, g, b, a, hasR, hasG, hasB, hasA);
            if (rgbRgba == null)
            {
                failureHint = "RGB → RGBA merge failed (output size).";
            }

            return rgbRgba;
        }

        private static byte[] AlphaOnlyToRgbaFlipped(int w, int h, int depthBits, byte[] alphaPlane)
        {
            var bpp = depthBits / 8;
            if (!TryComputePlaneByteCount(w, h, 4, out var rgbaLen))
            {
                return null;
            }

            var rgba = new byte[rgbaLen];
            for (var y = 0; y < h; y++)
            {
                var srcRow = y * w * bpp;
                var dstY = h - 1 - y;
                for (var x = 0; x < w; x++)
                {
                    var ii = srcRow + x * bpp;
                    var av = Sample8(alphaPlane, ii, depthBits);
                    var di = (dstY * w + x) * 4;
                    rgba[di] = 255;
                    rgba[di + 1] = 255;
                    rgba[di + 2] = 255;
                    rgba[di + 3] = av;
                }
            }

            return rgba;
        }

        /// <summary>
        /// Tries the compression code read from the file (big- and little-endian) first, then rejects any result whose size does not match the layer bounds.
        /// If mismatch, tries all modes 0–3 in order (for mislabeled channels).
        /// </summary>
        private static byte[] DecodeChannelPlaneRobust(
            byte[] payload,
            ushort compressionBe,
            ushort compressionLe,
            int w,
            int h,
            int depthBits,
            ushort psdFileVersion,
            int expectedPlaneSize,
            int bpp)
        {
            bool MatchesLayerBounds(byte[] plane)
            {
                if (plane == null)
                {
                    return false;
                }

                if (plane.Length == expectedPlaneSize)
                {
                    return true;
                }

                return w > 0 && bpp > 0 && plane.Length > 0 && plane.Length % (w * bpp) == 0;
            }

            var order = new ushort[6];
            var n = 0;
            void PushUnique(ushort mode)
            {
                if (mode > 3)
                {
                    return;
                }

                for (var i = 0; i < n; i++)
                {
                    if (order[i] == mode)
                    {
                        return;
                    }
                }

                order[n++] = mode;
            }

            PushUnique(compressionBe);
            PushUnique(compressionLe);
            for (ushort m = 0; m <= 3; m++)
            {
                PushUnique(m);
            }

            for (var i = 0; i < n; i++)
            {
                var p = DecodeChannelPlane(payload, order[i], w, h, depthBits, psdFileVersion);
                if (MatchesLayerBounds(p))
                {
                    return p;
                }
            }

            return null;
        }

        private static byte[] GrayscaleToRgbaFlipped(int w, int h, int depthBits, byte[] gray, byte[] a, bool hasA)
        {
            var bpp = depthBits / 8;
            if (!TryComputePlaneByteCount(w, h, 4, out var rgbaLen))
            {
                return null;
            }

            var rgba = new byte[rgbaLen];
            for (var y = 0; y < h; y++)
            {
                var srcRow = y * w * bpp;
                var dstY = h - 1 - y;
                for (var x = 0; x < w; x++)
                {
                    var ii = srcRow + x * bpp;
                    var g8 = Sample8(gray, ii, depthBits);
                    var ai = hasA ? Sample8(a, ii, depthBits) : (byte)255;
                    var di = (dstY * w + x) * 4;
                    rgba[di] = g8;
                    rgba[di + 1] = g8;
                    rgba[di + 2] = g8;
                    rgba[di + 3] = ai;
                }
            }

            return rgba;
        }

        private static byte[] InterleaveRgbToRgbaFlipped(
            int w,
            int h,
            int depthBits,
            byte[] r,
            byte[] g,
            byte[] b,
            byte[] a,
            bool hasR,
            bool hasG,
            bool hasB,
            bool hasA)
        {
            var bpp = depthBits / 8;
            if (!TryComputePlaneByteCount(w, h, 4, out var rgbaLen))
            {
                return null;
            }

            var rgba = new byte[rgbaLen];
            for (var y = 0; y < h; y++)
            {
                var srcRow = y * w * bpp;
                var dstY = h - 1 - y;
                for (var x = 0; x < w; x++)
                {
                    var ii = srcRow + x * bpp;
                    var rv = hasR ? Sample8(r, ii, depthBits) : (byte)0;
                    var gv = hasG ? Sample8(g, ii, depthBits) : (byte)0;
                    var bv = hasB ? Sample8(b, ii, depthBits) : (byte)0;
                    var av = hasA ? Sample8(a, ii, depthBits) : (byte)255;
                    var di = (dstY * w + x) * 4;
                    rgba[di] = rv;
                    rgba[di + 1] = gv;
                    rgba[di + 2] = bv;
                    rgba[di + 3] = av;
                }
            }

            return rgba;
        }

        private static byte Sample8(byte[] plane, int byteIndex, int depthBits)
        {
            if (depthBits == 8)
            {
                return plane[byteIndex];
            }

            var u = (ushort)((plane[byteIndex] << 8) | plane[byteIndex + 1]);
            return (byte)Mathf.Clamp(u >> 8, 0, 255);
        }

        /// <summary>
        /// Some PSDs write wrong compression code; if payload length equals full plane, treat as raw.
        /// </summary>
        private static byte[] TryDecodeChannelAsRawIfPayloadExact(byte[] payload, int expected)
        {
            if (payload == null || payload.Length != expected || expected <= 0)
            {
                return null;
            }

            var raw = new byte[expected];
            Buffer.BlockCopy(payload, 0, raw, 0, expected);
            return raw;
        }

        private static byte[] DecodeChannelPlane(byte[] payload, ushort compression, int w, int h, int depthBits, ushort psdFileVersion)
        {
            var bpp = depthBits / 8;
            if (!TryComputePlaneByteCount(w, h, bpp, out var expected))
            {
                return null;
            }

            switch (compression)
            {
                case 0:
                    if (payload.Length >= expected)
                    {
                        var raw = new byte[expected];
                        Buffer.BlockCopy(payload, 0, raw, 0, expected);
                        return raw;
                    }

                    // Tag says Raw but payload size does not match layer h; if it is a whole number of full rows, take it all as raw.
                    if (w > 0 && bpp > 0 && payload.Length > 0 && payload.Length % (w * bpp) == 0)
                    {
                        var rawVar = new byte[payload.Length];
                        Buffer.BlockCopy(payload, 0, rawVar, 0, payload.Length);
                        return rawVar;
                    }

                    // Tag says Raw but data looks RLE / size mismatch — try RLE or exact-length raw.
                    var rleMisTag = DecodeRleChannel(payload, w, h, depthBits, psdFileVersion);
                    return rleMisTag ?? TryDecodeChannelAsRawIfPayloadExact(payload, expected);
                case 1:
                    {
                        var rle = DecodeRleChannel(payload, w, h, depthBits, psdFileVersion);
                        return rle ?? TryDecodeChannelAsRawIfPayloadExact(payload, expected);
                    }
                case 2:
                    {
                        var zip = DecodeZipChannel(payload, expected, false, w, h, depthBits);
                        return zip ?? TryDecodeChannelAsRawIfPayloadExact(payload, expected);
                    }
                case 3:
                    {
                        var zip = DecodeZipChannel(payload, expected, true, w, h, depthBits);
                        return zip ?? TryDecodeChannelAsRawIfPayloadExact(payload, expected);
                    }
                default:
                    return TryDecodeChannelAsRawIfPayloadExact(payload, expected);
            }
        }

        /// <summary>
        /// RLE row length table: PSD (v1) 2 bytes per row; PSB (v2) 4 bytes per row (Adobe / psd-tools compatible).
        /// </summary>
        private static byte[] DecodeRleChannel(byte[] payload, int w, int h, int depthBits, ushort psdFileVersion)
        {
            var primary = psdFileVersion == 2 ? 4 : 2;
            var plane = DecodeRleChannelWithRowLenSize(payload, w, h, depthBits, primary, true);
            if (plane == null)
            {
                var alt = primary == 4 ? 2 : 4;
                plane = DecodeRleChannelWithRowLenSize(payload, w, h, depthBits, alt, true);
            }

            if (plane == null)
            {
                plane = DecodeRleChannelWithRowLenSize(payload, w, h, depthBits, primary, false);
            }

            if (plane == null)
            {
                var alt = primary == 4 ? 2 : 4;
                plane = DecodeRleChannelWithRowLenSize(payload, w, h, depthBits, alt, false);
            }

            return plane;
        }

        private static byte[] DecodeRleChannelWithRowLenSize(
            byte[] payload,
            int w,
            int h,
            int depthBits,
            int rowLenSize,
            bool rowCountsBigEndian)
        {
            var bpp = depthBits / 8;
            if (!TryComputePlaneByteCount(w, h, bpp, out var outPlaneLen))
            {
                return null;
            }

            var rowBytes = outPlaneLen / h;
            var tableSizeLong = (long)h * rowLenSize;
            if (tableSizeLong > payload.Length || tableSizeLong > int.MaxValue)
            {
                return null;
            }

            var tableSize = (int)tableSizeLong;
            if (payload.Length < tableSize)
            {
                return null;
            }

            // Adobe PSD: first compressed row lengths (table), then consecutive RLE row payloads.
            // (Old buggy build read lengths immediately after previous row data — broke multi-row decode.)
            var rowCompressedLens = new int[h];
            for (var y = 0; y < h; y++)
            {
                var tb = y * rowLenSize;
                if (rowLenSize == 2)
                {
                    if (rowCountsBigEndian)
                    {
                        rowCompressedLens[y] = (payload[tb] & 0xFF) << 8 | (payload[tb + 1] & 0xFF);
                    }
                    else
                    {
                        rowCompressedLens[y] = (payload[tb + 1] & 0xFF) << 8 | (payload[tb] & 0xFF);
                    }
                }
                else
                {
                    uint ulen;
                    if (rowCountsBigEndian)
                    {
                        ulen = ((uint)payload[tb] << 24) | ((uint)payload[tb + 1] << 16) |
                            ((uint)payload[tb + 2] << 8) | payload[tb + 3];
                    }
                    else
                    {
                        ulen = payload[tb] | ((uint)payload[tb + 1] << 8) | ((uint)payload[tb + 2] << 16) |
                            ((uint)payload[tb + 3] << 24);
                    }

                    if (ulen > int.MaxValue)
                    {
                        return null;
                    }

                    rowCompressedLens[y] = (int)ulen;
                }
            }

            var outPlane = new byte[outPlaneLen];
            var dataOffset = tableSize;
            for (var y = 0; y < h; y++)
            {
                var rowCompressedLen = rowCompressedLens[y];
                if ((long)dataOffset + rowCompressedLen > payload.Length)
                {
                    return null;
                }

                var rowComp = new byte[rowCompressedLen];
                Buffer.BlockCopy(payload, dataOffset, rowComp, 0, rowCompressedLen);
                dataOffset += rowCompressedLen;

                var rowOut = DecompressPackBits(rowComp, rowBytes);
                if (rowOut == null || rowOut.Length < rowBytes)
                {
                    return null;
                }

                Buffer.BlockCopy(rowOut, 0, outPlane, y * rowBytes, rowBytes);
            }

            if (dataOffset != payload.Length)
            {
                return null;
            }

            return outPlane;
        }

        /// <summary>
        /// ZIP: zlib compression; for prediction (3), Adobe/psd-tools compatible per-row delta (not whole buffer).
        /// </summary>
        private static byte[] DecodeZipChannel(byte[] payload, int expectedLen, bool prediction, int w, int h, int depthBits)
        {
            if (payload.Length == 0)
            {
                return null;
            }

            byte[] inflated = TryInflateZipPayload(payload);
            if (inflated == null || inflated.Length < expectedLen)
            {
                return null;
            }

            if (prediction)
            {
                if (depthBits == 8)
                {
                    ApplyPsdZipPrediction8PerRow(inflated, w, h);
                }
                else if (depthBits == 16)
                {
                    ApplyPsdZipPrediction16PerRow(inflated, w, h);
                }
            }

            var exact = new byte[expectedLen];
            Buffer.BlockCopy(inflated, 0, exact, 0, expectedLen);
            return exact;
        }

        private static byte[] TryInflateZipPayload(byte[] payload)
        {
            try
            {
                if (payload.Length > 2 && payload[0] == 0x78)
                {
                    using (var def = new DeflateStream(
                               new MemoryStream(payload, 2, payload.Length - 2),
                               CompressionMode.Decompress))
                    using (var outMs = new MemoryStream())
                    {
                        def.CopyTo(outMs);
                        return outMs.ToArray();
                    }
                }

                using (var ms = new MemoryStream(payload))
                using (var def = new DeflateStream(ms, CompressionMode.Decompress))
                using (var outMs = new MemoryStream())
                {
                    def.CopyTo(outMs);
                    return outMs.ToArray();
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>ZIP + prediction: per-row left-to-right cumulative delta (psd_tools _delta_decode, depth 8).</summary>
        private static void ApplyPsdZipPrediction8PerRow(byte[] data, int w, int h)
        {
            for (var y = 0; y < h; y++)
            {
                var row = y * w;
                for (var x = 0; x < w - 1; x++)
                {
                    var pos = row + x;
                    data[pos + 1] = (byte)((data[pos + 1] + data[pos]) & 0xff);
                }
            }
        }

        /// <summary>ZIP + prediction, 16 bpc: per-row delta on big-endian samples.</summary>
        private static void ApplyPsdZipPrediction16PerRow(byte[] data, int w, int h)
        {
            if (data.Length < w * h * 2)
            {
                return;
            }

            for (var y = 0; y < h; y++)
            {
                var row = y * w * 2;
                for (var x = 0; x < w - 1; x++)
                {
                    var pos = row + x * 2;
                    var v0 = (ushort)((data[pos] << 8) | data[pos + 1]);
                    var v1 = (ushort)((data[pos + 2] << 8) | data[pos + 3]);
                    var sum = (uint)(v0 + v1) & 0xffff;
                    data[pos + 2] = (byte)(sum >> 8);
                    data[pos + 3] = (byte)(sum & 0xff);
                }
            }
        }

        /// <summary>Macintosh PackBits — Photoshop RLE.</summary>
        private static byte[] DecompressPackBits(byte[] input, int expectedLen)
        {
            var output = new System.Collections.Generic.List<byte>(expectedLen);
            var i = 0;
            while (output.Count < expectedLen && i < input.Length)
            {
                var n = input[i++];
                if (n == 128)
                {
                    continue;
                }

                if (n > 128)
                {
                    var count = 257 - n;
                    if (i >= input.Length)
                    {
                        return null;
                    }

                    var val = input[i++];
                    for (var k = 0; k < count && output.Count < expectedLen; k++)
                    {
                        output.Add(val);
                    }
                }
                else
                {
                    var count = n + 1;
                    for (var k = 0; k < count; k++)
                    {
                        if (i >= input.Length || output.Count >= expectedLen)
                        {
                            return null;
                        }

                        output.Add(input[i++]);
                    }
                }
            }

            return output.Count == expectedLen ? output.ToArray() : null;
        }

        /// <summary>
        /// Advances by channel blob length; if truncated at boundary, consumes as much as possible.
        /// Full consumption is intended so the stream stays aligned for following layers.
        /// </summary>
        private static bool TryConsumeChannelBytes(BinaryReader br, ulong totalLen, long maxExclusiveEnd)
        {
            if (totalLen == 0)
            {
                return true;
            }

            var remaining = totalLen;
            while (remaining > 0)
            {
                var pos = br.BaseStream.Position;
                if (pos >= maxExclusiveEnd)
                {
                    return false;
                }

                var maxStep = maxExclusiveEnd - pos;
                if (maxStep <= 0)
                {
                    return false;
                }

                var step = (long)Math.Min((ulong)maxStep, remaining);
                if (step <= 0)
                {
                    return false;
                }

                br.BaseStream.Seek(step, SeekOrigin.Current);
                remaining -= (ulong)step;
            }

            return true;
        }
    }
}
#endif
