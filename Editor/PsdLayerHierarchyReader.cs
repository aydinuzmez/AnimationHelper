#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AnimationHelper
{
    /// <summary>
    /// Reads layer records (and group structure when possible) from a Photoshop PSD.
    /// Layer order in the file is bottom-to-top; the Photoshop panel is top-to-bottom (reversed).
    /// </summary>
    internal static class PsdLayerHierarchyReader
    {
        internal sealed class LayerRecord
        {
            public string Name = string.Empty;
            /// <summary>-1 = normal layer; lsct: 1 = open folder, 2 = closed folder, 3 = bounding section divider (group end).</summary>
            public int SectionDividerType = -1;
            public bool IsPassThroughGroup;
            /// <summary>Eye icon is off in Photoshop. For a group this is on its opening record (lsct 1 or 2).</summary>
            public bool IsHidden;
            public int Top;
            public int Left;
            public int Bottom;
            public int Right;
            public ushort ChannelCount;
            public short[] ChannelIds;
            /// <summary>Channel image data size (PSD: 4 bytes, PSB: 8 bytes read).</summary>
            public ulong[] ChannelLengths;
        }

        internal static bool TryRead(string absolutePath, out List<LayerRecord> bottomToTop, out string error)
        {
            bottomToTop = null;
            error = null;

            if (string.IsNullOrEmpty(absolutePath) || !File.Exists(absolutePath))
            {
                error = "File not found.";
                return false;
            }

            try
            {
                using var fs = File.OpenRead(absolutePath);
                using var br = new BinaryReader(fs);

                if (!ReadPsdThroughLayerRecords(
                        br,
                        out bottomToTop,
                        out var layerInfoDataStart,
                        out var layerInfoLen,
                        out _,
                        out _,
                        out _,
                        out _,
                        out _,
                        out _,
                        out error))
                {
                    return false;
                }

                var afterRecords = br.BaseStream.Position;
                var layerInfoEnd = layerInfoDataStart + layerInfoLen;
                var skipChannels = layerInfoEnd - afterRecords;
                if (skipChannels > 0)
                {
                    br.BaseStream.Seek(skipChannels, SeekOrigin.Current);
                }

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                bottomToTop = null;
                return false;
            }
        }

        /// <summary>
        /// Reads layer pixels from raw PSD (RGB or Gray, 8/16 bit; Raw/RLE/ZIP). Unity PSD Importer not required.
        /// </summary>
        internal static bool TryReadWithPixels(
            string absolutePath,
            out List<LayerRecord> bottomToTop,
            out byte[][] rgbaByLayerIndex,
            out int documentWidthPixels,
            out int documentHeightPixels,
            out string error)
        {
            bottomToTop = null;
            rgbaByLayerIndex = null;
            documentWidthPixels = 0;
            documentHeightPixels = 0;
            error = null;

            if (string.IsNullOrEmpty(absolutePath) || !File.Exists(absolutePath))
            {
                error = "File not found.";
                return false;
            }

            try
            {
                using var fs = File.OpenRead(absolutePath);
                using var br = new BinaryReader(fs);

                if (!ReadPsdThroughLayerRecords(
                        br,
                        out bottomToTop,
                        out var layerInfoDataStart,
                        out var layerInfoLen,
                        out var layerMaskSectionEnd,
                        out var depthBits,
                        out var colorMode,
                        out var fileVersion,
                        out documentWidthPixels,
                        out documentHeightPixels,
                        out error))
                {
                    return false;
                }

                if (colorMode != 1 && colorMode != 3)
                {
                    error = "Only Grayscale (mode 1) or RGB (mode 3) PSD supported; convert CMYK etc. and try again.";
                    return false;
                }

                if (depthBits != 8 && depthBits != 16)
                {
                    error = "Only 8 or 16 bits per channel PSD supported.";
                    return false;
                }

                // L1 = layer count + layer records + channel image data (Adobe / psd-tools LayerInfo._read_body).
                var layerInfoEnd = layerInfoDataStart + layerInfoLen;
                // Theoretical bound is layerInfoEnd; some files have inconsistent recorded lengths,
                // so clamp to end of layer+mask section (previous behavior).
                var channelReadMaxExclusive = Math.Min(layerMaskSectionEnd, fs.Length);
                rgbaByLayerIndex = PsdLayerPixelDecoder.DecodeAllLayers(
                    br,
                    bottomToTop,
                    depthBits,
                    colorMode,
                    channelReadMaxExclusive,
                    fileVersion);

                var posAfter = br.BaseStream.Position;
                if (posAfter < layerInfoEnd)
                {
                    br.BaseStream.Position = layerInfoEnd;
                }

                if (br.BaseStream.Position != layerMaskSectionEnd)
                {
                    br.BaseStream.Position = layerMaskSectionEnd;
                }

                return true;
            }
            catch (Exception ex)
            {
                // EditorUtility.DisplayDialog message cannot be null/empty; ex.Message may be blank.
                error = string.IsNullOrWhiteSpace(ex.Message) ? ex.ToString() : ex.Message;
                bottomToTop = null;
                rgbaByLayerIndex = null;
                documentWidthPixels = 0;
                documentHeightPixels = 0;
                return false;
            }
        }

        private static bool ReadPsdThroughLayerRecords(
            BinaryReader br,
            out List<LayerRecord> bottomToTop,
            out long layerInfoDataStart,
            out long layerInfoLen,
            out long layerMaskSectionEnd,
            out ushort depthBits,
            out ushort colorMode,
            out ushort fileVersion,
            out int documentWidthPixels,
            out int documentHeightPixels,
            out string error)
        {
            bottomToTop = null;
            layerInfoDataStart = 0;
            layerInfoLen = 0;
            layerMaskSectionEnd = 0;
            fileVersion = 0;
            depthBits = 0;
            colorMode = 0;
            documentWidthPixels = 0;
            documentHeightPixels = 0;
            error = null;

            var sig = br.ReadBytes(4);
            if (sig.Length != 4 || sig[0] != 0x38 || sig[1] != 0x42 || sig[2] != 0x50 || sig[3] != 0x53)
            {
                error = "Not a valid PSD (8BPS) file.";
                return false;
            }

            var version = ReadUInt16BE(br);
            fileVersion = version;
            if (version != 1 && version != 2)
            {
                error = "Unsupported PSD version.";
                return false;
            }

            br.BaseStream.Seek(6, SeekOrigin.Current);
            ReadUInt16BE(br);
            var rows32 = ReadUInt32BE(br);
            var cols32 = ReadUInt32BE(br);
            documentHeightPixels = rows32 > int.MaxValue ? int.MaxValue : (int)rows32;
            documentWidthPixels = cols32 > int.MaxValue ? int.MaxValue : (int)cols32;
            depthBits = ReadUInt16BE(br);
            colorMode = ReadUInt16BE(br);

            var colorModeLen = ReadUInt32BE(br);
            br.BaseStream.Seek(colorModeLen, SeekOrigin.Current);

            var imageResourcesLen = ReadUInt32BE(br);
            br.BaseStream.Seek(imageResourcesLen, SeekOrigin.Current);

            var layerAndMaskSectionLen = version == 1 ? (long)ReadUInt32BE(br) : (long)ReadUInt64BE(br);
            if (layerAndMaskSectionLen == 0)
            {
                error = "This PSD has no layer information.";
                return false;
            }

            var layerMaskSectionStart = br.BaseStream.Position;

            layerInfoLen = version == 1 ? ReadUInt32BE(br) : (long)ReadUInt64BE(br);
            if (layerInfoLen == 0)
            {
                error = "Layer information section is empty.";
                return false;
            }

            layerInfoDataStart = br.BaseStream.Position;

            var layerCountSigned = ReadInt16BE(br);
            var layerCount = layerCountSigned < 0 ? -layerCountSigned : layerCountSigned;

            bottomToTop = new List<LayerRecord>(layerCount);
            for (var i = 0; i < layerCount; i++)
            {
                var rec = new LayerRecord();
                rec.Top = ReadInt32BE(br);
                rec.Left = ReadInt32BE(br);
                rec.Bottom = ReadInt32BE(br);
                rec.Right = ReadInt32BE(br);

                var channels = ReadUInt16BE(br);
                rec.ChannelCount = channels;
                rec.ChannelIds = new short[channels];
                rec.ChannelLengths = new ulong[channels];
                for (var c = 0; c < channels; c++)
                {
                    rec.ChannelIds[c] = ReadInt16BE(br);
                    rec.ChannelLengths[c] = version == 1 ? ReadUInt32BE(br) : ReadUInt64BE(br);
                }

                var blendSig = br.ReadBytes(4);
                var blendKey = br.ReadBytes(4);
                br.ReadByte(); // opacity
                br.ReadByte(); // clipping
                var flags = br.ReadByte();
                br.ReadByte(); // filler
                rec.IsHidden = (flags & 0x02) != 0;

                var extraLen = ReadUInt32BE(br);
                var extraStart = br.BaseStream.Position;
                var extraEnd = extraStart + extraLen;

                if (blendSig.Length == 4 && blendSig[0] == (byte)'8' && blendSig[1] == (byte)'B' &&
                    blendSig[2] == (byte)'I' && blendSig[3] == (byte)'M' &&
                    blendKey.Length == 4 && blendKey[0] == (byte)'p' && blendKey[1] == (byte)'a' &&
                    blendKey[2] == (byte)'s' && blendKey[3] == (byte)'s')
                {
                    rec.IsPassThroughGroup = true;
                }

                ParseLayerExtraData(br, extraStart, extraEnd, rec);
                br.BaseStream.Position = extraEnd;
                bottomToTop.Add(rec);
            }

            layerMaskSectionEnd = layerMaskSectionStart + layerAndMaskSectionLen;
            return true;
        }

        private static void ParseLayerExtraData(BinaryReader br, long extraStart, long extraEnd, LayerRecord rec)
        {
            br.BaseStream.Position = extraStart;

            var maskSize = ReadUInt32BE(br);
            br.BaseStream.Seek(maskSize, SeekOrigin.Current);

            var blendRangesSize = ReadUInt32BE(br);
            br.BaseStream.Seek(blendRangesSize, SeekOrigin.Current);

            if (br.BaseStream.Position >= extraEnd)
            {
                return;
            }

            var nameLen = br.ReadByte();
            var nameBytes = nameLen > 0 ? br.ReadBytes(nameLen) : Array.Empty<byte>();
            var pad = (4 - ((1 + nameLen) % 4)) % 4;
            br.BaseStream.Seek(pad, SeekOrigin.Current);

            if (nameBytes.Length > 0)
            {
                rec.Name = Encoding.ASCII.GetString(nameBytes);
            }

            while (br.BaseStream.Position + 12 <= extraEnd)
            {
                var sig = br.ReadBytes(4);
                if (sig.Length != 4)
                {
                    break;
                }

                var key = br.ReadBytes(4);
                var len = ReadUInt32BE(br);
                var dataLen = (int)len;
                if (dataLen < 0)
                {
                    break;
                }

                var padded = (dataLen + 1) & ~1;
                if (sig[0] == (byte)'8' && sig[1] == (byte)'B' && sig[2] == (byte)'I' && sig[3] == (byte)'M')
                {
                    var k = Encoding.ASCII.GetString(key);
                    var payload = dataLen > 0 ? br.ReadBytes(dataLen) : Array.Empty<byte>();
                    var padSkip = padded - dataLen;
                    if (padSkip > 0)
                    {
                        br.BaseStream.Seek(padSkip, SeekOrigin.Current);
                    }

                    if (k == "luni" && payload.Length >= 4)
                    {
                        var uniCount = (int)(((uint)payload[0] << 24) | ((uint)payload[1] << 16) | ((uint)payload[2] << 8) | payload[3]);
                        if (uniCount > 0 && payload.Length >= 4 + uniCount * 2)
                        {
                            var sb = new StringBuilder(uniCount);
                            for (var u = 0; u < uniCount && 4 + u * 2 + 1 < payload.Length; u++)
                            {
                                var ch = (ushort)((payload[4 + u * 2] << 8) | payload[4 + u * 2 + 1]);
                                if (ch == 0)
                                {
                                    break;
                                }

                                sb.Append((char)ch);
                            }

                            rec.Name = sb.ToString();
                        }
                    }
                    else if (k == "lsct" && payload.Length >= 4)
                    {
                        var st = (uint)((payload[0] << 24) | (payload[1] << 16) | (payload[2] << 8) | payload[3]);
                        if (st <= 3)
                        {
                            rec.SectionDividerType = (int)st;
                        }
                    }
                }
                else
                {
                    br.BaseStream.Seek(padded, SeekOrigin.Current);
                }

                if (br.BaseStream.Position > extraEnd)
                {
                    break;
                }
            }
        }

        private static uint ReadUInt32BE(BinaryReader br)
        {
            var b = br.ReadBytes(4);
            if (b.Length != 4)
            {
                return 0;
            }

            return (uint)((b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3]);
        }

        private static ulong ReadUInt64BE(BinaryReader br)
        {
            var b = br.ReadBytes(8);
            if (b.Length != 8)
            {
                return 0;
            }

            return ((ulong)b[0] << 56) | ((ulong)b[1] << 48) | ((ulong)b[2] << 40) | ((ulong)b[3] << 32) |
                ((ulong)b[4] << 24) | ((ulong)b[5] << 16) | ((ulong)b[6] << 8) | b[7];
        }

        private static int ReadInt32BE(BinaryReader br)
        {
            return (int)ReadUInt32BE(br);
        }

        private static ushort ReadUInt16BE(BinaryReader br)
        {
            var b = br.ReadBytes(2);
            if (b.Length != 2)
            {
                return 0;
            }

            return (ushort)((b[0] << 8) | b[1]);
        }

        private static short ReadInt16BE(BinaryReader br)
        {
            return (short)ReadUInt16BE(br);
        }

        internal static PsdTreeNode BuildTree(List<LayerRecord> bottomToTop)
        {
            var root = new PsdTreeNode { Name = "PSD Root", IsGroup = true };

            if (bottomToTop == null || bottomToTop.Count == 0)
            {
                return root;
            }

            var ordered = new List<LayerRecord>(bottomToTop.Count);
            for (var i = bottomToTop.Count - 1; i >= 0; i--)
            {
                ordered.Add(bottomToTop[i]);
            }

            var stack = new Stack<PsdTreeNode>();
            stack.Push(root);
            var seenNames = new HashSet<string>(StringComparer.Ordinal);

            for (var k = 0; k < ordered.Count; k++)
            {
                var layer = ordered[k];
                if (layer.SectionDividerType == 3)
                {
                    if (stack.Count > 1)
                    {
                        stack.Pop();
                    }

                    continue;
                }

                if (layer.SectionDividerType == 1 || layer.SectionDividerType == 2)
                {
                    var baseName = string.IsNullOrEmpty(layer.Name) ? "Group" : layer.Name.Trim();
                    var g = new PsdTreeNode
                    {
                        Name = PsdEditorNaming.UniqueHierarchyName(baseName, seenNames),
                        IsGroup = true,
                        IsHidden = layer.IsHidden,
                        LayerBoundsLeft = layer.Left,
                        LayerBoundsTop = layer.Top,
                        LayerBoundsRight = layer.Right,
                        LayerBoundsBottom = layer.Bottom,
                        LayerWidth = Math.Abs(layer.Right - layer.Left),
                        LayerHeight = Math.Abs(layer.Bottom - layer.Top)
                    };
                    stack.Peek().Children.Add(g);
                    stack.Push(g);
                    continue;
                }

                if (layer.IsPassThroughGroup && string.IsNullOrEmpty(layer.Name) && layer.SectionDividerType < 0)
                {
                    continue;
                }

                if (layer.Name.StartsWith("</", StringComparison.Ordinal))
                {
                    continue;
                }

                var trimmed = string.IsNullOrWhiteSpace(layer.Name)
                    ? $"Layer_{bottomToTop.Count - 1 - k}"
                    : layer.Name.Trim();
                var bti = bottomToTop.Count - 1 - k;
                var lw = Math.Abs(layer.Right - layer.Left);
                var lh = Math.Abs(layer.Bottom - layer.Top);
                var leaf = new PsdTreeNode
                {
                    Name = PsdEditorNaming.UniqueHierarchyName(trimmed, seenNames),
                    SourceLayerName = trimmed,
                    IsGroup = false,
                    IsHidden = layer.IsHidden,
                    SourceBottomToTopLayerIndex = bti,
                    LayerBoundsLeft = layer.Left,
                    LayerBoundsTop = layer.Top,
                    LayerBoundsRight = layer.Right,
                    LayerBoundsBottom = layer.Bottom,
                    LayerWidth = lw,
                    LayerHeight = lh
                };
                stack.Peek().Children.Add(leaf);
            }

            return root;
        }

        internal static void CollectLeavesDepthFirst(PsdTreeNode node, List<PsdTreeNode> outLeaves)
        {
            if (node == null || outLeaves == null)
            {
                return;
            }

            if (!node.IsGroup)
            {
                outLeaves.Add(node);
                return;
            }

            foreach (var c in node.Children)
            {
                CollectLeavesDepthFirst(c, outLeaves);
            }
        }
    }

    internal sealed class PsdTreeNode
    {
        public string Name = string.Empty;
        /// <summary>Original PSD layer name (for sprite matching).</summary>
        public string SourceLayerName = string.Empty;
        /// <summary>Layer index in file (bottom-to-top; matches rgbaByLayerIndex).</summary>
        public int SourceBottomToTopLayerIndex = -1;
        /// <summary>Layer bounds in PSD document pixels (Adobe: left/top corner, Y downward).</summary>
        public int LayerBoundsLeft;
        public int LayerBoundsTop;
        public int LayerBoundsRight;
        public int LayerBoundsBottom;
        public int LayerWidth;
        public int LayerHeight;
        public bool IsGroup;
        /// <summary>Hidden in Photoshop; a hidden group does not mark its children.</summary>
        public bool IsHidden;
        public readonly List<PsdTreeNode> Children = new List<PsdTreeNode>();
    }
}
#endif
