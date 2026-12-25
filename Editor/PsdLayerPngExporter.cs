#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AnimationHelper
{
    /// <summary>
    /// Writes PNG from raw RGBA (PSD decoder) and imports as Sprite — Unity PSD Importer not required.
    /// </summary>
    internal static class PsdLayerPngExporter
    {
        internal const float DefaultSpritePixelsPerUnit = 156f;

        /// <summary>
        /// Output folder must be under Assets (e.g. Assets/PsdExternalImport/foo_layers).
        /// </summary>
        /// <param name="allLayersFallback">If no leaves in tree or no match, try PNG from all layer indices.</param>
        /// <param name="treeRootForSpriteLookup">Used to attach sprite to the correct leaf in flat export (may be null).</param>
        /// <param name="confirmOverwrite">Asked with the asset paths that already exist, before anything is written; false stops the export.</param>
        /// <param name="cancelled">True when <paramref name="confirmOverwrite" /> declined; nothing was written.</param>
        internal static bool TryExportPngsFromDecodedRgba(
            string exportFolderAssetPath,
            IReadOnlyList<PsdTreeNode> leavesInOrder,
            byte[][] rgbaByLayerIndex,
            IReadOnlyList<PsdLayerHierarchyReader.LayerRecord> allLayersFallback,
            PsdTreeNode treeRootForSpriteLookup,
            float pixelsPerUnit,
            Func<IReadOnlyList<string>, bool> confirmOverwrite,
            out Dictionary<PsdTreeNode, Sprite> spritesByNode,
            out bool cancelled,
            out string error)
        {
            spritesByNode = null;
            cancelled = false;
            error = null;

            if (string.IsNullOrEmpty(exportFolderAssetPath) || !exportFolderAssetPath.StartsWith("Assets/", StringComparison.Ordinal))
            {
                error = "PNG output folder must be under Assets.";
                return false;
            }

            if (leavesInOrder == null || rgbaByLayerIndex == null)
            {
                error = "No layer data.";
                return false;
            }

            exportFolderAssetPath = exportFolderAssetPath.Replace("\\", "/");

            // Ignore case: "Eye" and "eye" are the same file on default macOS and Windows disks.
            var usedStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pending = new List<(PsdTreeNode leaf, string relPng, string absPng, byte[] pngBytes)>();

            void AppendExport(PsdTreeNode leafOrNull, int layerIdx, string displayName, int layerW, int layerH, byte[] rgba)
            {
                if (rgba == null || rgba.Length < 4)
                {
                    return;
                }

                if (!TryResolveExportDimensions(layerW, layerH, rgba.Length, out var w, out var h))
                {
                    return;
                }

                var stem = PsdEditorNaming.MakeUniqueFileStem(
                    PsdEditorNaming.SanitizeFileName(displayName),
                    usedStems);
                var relPng = $"{exportFolderAssetPath}/{stem}.png".Replace("\\", "/");
                var abs = Path.GetFullPath(Path.Combine(Application.dataPath, relPng.Substring("Assets/".Length)));

                byte[] pngBytes;
                try
                {
                    var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                    tex.LoadRawTextureData(rgba);
                    tex.Apply();
                    pngBytes = tex.EncodeToPNG();
                    UnityEngine.Object.DestroyImmediate(tex);
                }
                catch
                {
                    return;
                }

                if (pngBytes == null || pngBytes.Length == 0)
                {
                    return;
                }

                var nodeForDict = leafOrNull;
                if (nodeForDict == null && treeRootForSpriteLookup != null && layerIdx >= 0)
                {
                    nodeForDict = FindLeafBySourceIndex(treeRootForSpriteLookup, layerIdx);
                }

                pending.Add((nodeForDict, relPng, abs, pngBytes));
            }

            foreach (var leaf in leavesInOrder)
            {
                if (leaf.IsGroup || leaf.SourceBottomToTopLayerIndex < 0)
                {
                    continue;
                }

                var idx = leaf.SourceBottomToTopLayerIndex;
                if (idx >= rgbaByLayerIndex.Length)
                {
                    continue;
                }

                AppendExport(leaf, idx, leaf.Name, leaf.LayerWidth, leaf.LayerHeight, rgbaByLayerIndex[idx]);
            }

            if (pending.Count == 0 && allLayersFallback != null && allLayersFallback.Count > 0)
            {
                for (var i = 0; i < allLayersFallback.Count && i < rgbaByLayerIndex.Length; i++)
                {
                    var rec = allLayersFallback[i];
                    var lw = Math.Abs(rec.Right - rec.Left);
                    var lh = Math.Abs(rec.Bottom - rec.Top);
                    var nm = string.IsNullOrWhiteSpace(rec.Name) ? $"Layer_{i}" : rec.Name.Trim();
                    AppendExport(null, i, nm, lw, lh, rgbaByLayerIndex[i]);
                }
            }

            if (pending.Count == 0)
            {
                var nullRgba = 0;
                var nonNull = 0;
                for (var i = 0; i < rgbaByLayerIndex.Length; i++)
                {
                    if (rgbaByLayerIndex[i] == null)
                    {
                        nullRgba++;
                    }
                    else
                    {
                        nonNull++;
                    }
                }

                var hint = PsdLayerPixelDecoder.LastFirstLayerDecodeHint;
                var hintPart = string.IsNullOrEmpty(hint) ? string.Empty : $" Hint (layers with pixels prioritized): {hint}";

                error =
                    $"No layer could be written as PNG (pixel decode failed or write failed). " +
                    $"Layer count: {rgbaByLayerIndex.Length}, decoded null: {nullRgba}, decoded non-null: {nonNull}, " +
                    $"tree leaves: {leavesInOrder.Count}. " +
                    $"If all decodes are null, re-save the PSD as RGB 8 bits/channel with «Maximum Compatibility»; " +
                    $"some files break with channel compression or misaligned extra data reads.{hintPart}";
                return false;
            }

            var existing = pending.Where(p => File.Exists(p.absPng)).Select(p => p.relPng).ToList();
            if (existing.Count > 0 && confirmOverwrite != null && !confirmOverwrite(existing))
            {
                cancelled = true;
                return false;
            }

            if (!AssetDatabase.IsValidFolder(exportFolderAssetPath))
            {
                var folderName = Path.GetFileName(exportFolderAssetPath);
                var parentOfFolder = Path.GetDirectoryName(exportFolderAssetPath)?.Replace("\\", "/");
                if (string.IsNullOrEmpty(parentOfFolder))
                {
                    error = "Could not create output folder.";
                    return false;
                }

                AssetDatabase.CreateFolder(parentOfFolder, folderName);
            }

            foreach (var (_, _, absPng, pngBytes) in pending)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(absPng) ?? string.Empty);
                    File.WriteAllBytes(absPng, pngBytes);
                }
                catch (Exception ex)
                {
                    error = $"Could not write PNG: {ex.Message}";
                    return false;
                }
            }

            AssetDatabase.Refresh();

            spritesByNode = new Dictionary<PsdTreeNode, Sprite>();

            foreach (var (leaf, relPng, _, _) in pending)
            {
                if (leaf == null)
                {
                    continue;
                }

                var ti = AssetImporter.GetAtPath(relPng) as TextureImporter;
                if (ti != null)
                {
                    ti.textureType = TextureImporterType.Sprite;
                    ti.spriteImportMode = SpriteImportMode.Single;
                    ti.spritePixelsPerUnit = pixelsPerUnit > 0f ? pixelsPerUnit : DefaultSpritePixelsPerUnit;
                    ti.mipmapEnabled = false;
                    ti.filterMode = FilterMode.Bilinear;
                    ti.alphaIsTransparency = true;
                    ti.SaveAndReimport();
                }

                var loaded = AssetDatabase.LoadAssetAtPath<Sprite>(relPng);
                if (loaded == null)
                {
                    var sub = AssetDatabase.LoadAllAssetsAtPath(relPng);
                    loaded = sub.OfType<Sprite>().FirstOrDefault();
                }

                if (loaded != null)
                {
                    spritesByNode[leaf] = loaded;
                }
            }

            return true;
        }

        private static PsdTreeNode FindLeafBySourceIndex(PsdTreeNode node, int sourceBottomToTopIndex)
        {
            if (node == null)
            {
                return null;
            }

            if (!node.IsGroup && node.SourceBottomToTopLayerIndex == sourceBottomToTopIndex)
            {
                return node;
            }

            foreach (var c in node.Children)
            {
                var f = FindLeafBySourceIndex(c, sourceBottomToTopIndex);
                if (f != null)
                {
                    return f;
                }
            }

            return null;
        }

        /// <summary>
        /// Resolved RGBA length may disagree with PSD bounds; w/h are derived from pixel count when needed.
        /// </summary>
        private static bool TryResolveExportDimensions(int leafW, int leafH, int rgbaByteLength, out int w, out int h)
        {
            w = 0;
            h = 0;
            if (rgbaByteLength % 4 != 0)
            {
                return false;
            }

            var pixels = rgbaByteLength / 4;
            if (pixels == 0)
            {
                return false;
            }

            var aw = Math.Abs(leafW);
            var ah = Math.Abs(leafH);

            if (aw > 0 && ah > 0 && aw * ah == pixels)
            {
                w = aw;
                h = ah;
                return true;
            }

            if (aw > 0 && pixels % aw == 0)
            {
                var dh = pixels / aw;
                if (dh > 0)
                {
                    w = aw;
                    h = dh;
                    return true;
                }
            }

            if (ah > 0 && pixels % ah == 0)
            {
                var dw = pixels / ah;
                if (dw > 0)
                {
                    w = dw;
                    h = ah;
                    return true;
                }
            }

            var s = (int)Math.Sqrt(pixels);
            if (s * s == pixels)
            {
                w = h = s;
                return true;
            }

            var bestScore = long.MaxValue;
            var bestW = 0;
            var bestH = 0;
            var lim = (int)Math.Sqrt(pixels);
            for (var d = 1; d <= lim; d++)
            {
                if (pixels % d != 0)
                {
                    continue;
                }

                var wCand = pixels / d;
                var hCand = d;
                TryScoreFactorPair(aw, ah, wCand, hCand, ref bestScore, ref bestW, ref bestH);
                TryScoreFactorPair(aw, ah, hCand, wCand, ref bestScore, ref bestW, ref bestH);
            }

            if (bestW > 0 && bestH > 0 && bestScore < long.MaxValue)
            {
                w = bestW;
                h = bestH;
                return true;
            }

            return false;
        }

        private static void TryScoreFactorPair(int aw, int ah, int wCand, int hCand, ref long bestScore, ref int bestW, ref int bestH)
        {
            if (wCand <= 0 || hCand <= 0)
            {
                return;
            }

            long score;
            if (aw > 0 && ah > 0)
            {
                score = Math.Abs((long)wCand - aw) + Math.Abs((long)hCand - ah);
            }
            else
            {
                score = Math.Abs((long)wCand - hCand);
            }

            if (score < bestScore)
            {
                bestScore = score;
                bestW = wCand;
                bestH = hCand;
            }
        }
    }
}
#endif
