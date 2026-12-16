#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace AnimationHelper
{
    /// <summary>
    /// When the custom PSD byte decoder fails: copies the file under Assets and matches
    /// Sprites produced by <c>com.unity.2d.psdimporter</c> to layer names.
    /// </summary>
    internal static class PsdUnityPsdImportBridge
    {
        internal static bool TryAssignSpritesFromUnityImportedPsd(
            string absolutePsdPath,
            string exportFolderAssetPath,
            string stem,
            IReadOnlyList<PsdTreeNode> leaves,
            float pixelsPerUnit,
            out Dictionary<PsdTreeNode, Sprite> spritesByNode,
            out string error)
        {
            spritesByNode = null;
            error = null;

            if (string.IsNullOrEmpty(absolutePsdPath) || !File.Exists(absolutePsdPath))
            {
                error = "PSD file not found.";
                return false;
            }

            if (string.IsNullOrEmpty(exportFolderAssetPath) ||
                !exportFolderAssetPath.StartsWith("Assets/", StringComparison.Ordinal))
            {
                error = "Output folder must be under Assets.";
                return false;
            }

            if (leaves == null || leaves.Count == 0)
            {
                error = "No leaf layers to match.";
                return false;
            }

            exportFolderAssetPath = exportFolderAssetPath.Replace("\\", "/");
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

            var safeStem = string.IsNullOrEmpty(stem) ? "psd" : stem;
            var destRel = $"{exportFolderAssetPath}/{safeStem}_unity_import.psd".Replace("\\", "/");
            var absDest = Path.GetFullPath(
                Path.Combine(Application.dataPath, destRel.Substring("Assets/".Length)));

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(absDest) ?? string.Empty);
                File.Copy(absolutePsdPath, absDest, true);
            }
            catch (Exception ex)
            {
                error = $"Could not copy PSD into Assets: {ex.Message}";
                return false;
            }

            AssetDatabase.ImportAsset(destRel, ImportAssetOptions.ForceUpdate);

            // No direct reference to Unity.2D.Psdimporter.Editor assembly; reflection keeps project compiling without the package.
            TryApplyPsdImporterSettingsViaReflection(destRel, pixelsPerUnit);

            var subAssets = AssetDatabase.LoadAllAssetsAtPath(destRel);
            var sprites = subAssets
                .OfType<Sprite>()
                .Where(s => s != null && !string.IsNullOrEmpty(s.name))
                .ToList();

            if (sprites.Count == 0)
            {
                error =
                    "PSD imported but there are no Sprite sub-assets (usually the «2D PSD Importer» package is missing). " +
                    "Window → Package Manager → Unity Registry → add «2D PSD Importer» (com.unity.2d.psdimporter), then try again.";
                return false;
            }

            spritesByNode = new Dictionary<PsdTreeNode, Sprite>();
            var usedNames = new HashSet<string>(StringComparer.Ordinal);

            foreach (var leaf in leaves)
            {
                if (leaf == null || leaf.IsGroup)
                {
                    continue;
                }

                var spr = FindBestSpriteMatch(sprites, leaf, usedNames);
                if (spr != null)
                {
                    spritesByNode[leaf] = spr;
                    usedNames.Add(spr.name);
                }
            }

            if (spritesByNode.Count == 0)
            {
                var sample = string.Join(
                    ", ",
                    sprites.Take(8).Select(s => s.name));
                error =
                    "Unity PSD Importer produced Sprites but none matched layer names. " +
                    $"Example Sprite names: {sample}";
                return false;
            }

            AssetDatabase.Refresh();
            return true;
        }

        /// <summary>
        /// Applies settings via reflection without linking <c>UnityEditor.U2D.PSD.PSDImporter</c> directly.
        /// </summary>
        private static void TryApplyPsdImporterSettingsViaReflection(string assetPath, float pixelsPerUnit)
        {
            var importer = AssetImporter.GetAtPath(assetPath);
            if (importer == null || importer.GetType().Name != "PSDImporter")
            {
                return;
            }

            var t = importer.GetType();
            TrySetPublicInstanceProperty(t, importer, "textureType", TextureImporterType.Sprite);
            TrySetPublicInstanceProperty(t, importer, "spritePixelsPerUnit", pixelsPerUnit);
            TrySetPublicInstanceProperty(t, importer, "filterMode", FilterMode.Bilinear);
            importer.SaveAndReimport();
        }

        private static void TrySetPublicInstanceProperty(Type type, object target, string name, object value)
        {
            try
            {
                var p = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                if (p == null || !p.CanWrite || value == null)
                {
                    return;
                }

                var pt = p.PropertyType;
                object v = value;
                if (!pt.IsInstanceOfType(value))
                {
                    v = Convert.ChangeType(value, pt);
                }

                p.SetValue(target, v);
            }
            catch
            {
                // Import continues if settings cannot be applied.
            }
        }

        private static Sprite FindBestSpriteMatch(
            IReadOnlyList<Sprite> sprites,
            PsdTreeNode leaf,
            HashSet<string> usedNames)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(leaf.SourceLayerName))
            {
                candidates.Add(leaf.SourceLayerName.Trim());
            }

            if (!string.IsNullOrWhiteSpace(leaf.Name))
            {
                candidates.Add(leaf.Name.Trim());
            }

            if (candidates.Count == 0)
            {
                return null;
            }

            candidates = candidates.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            foreach (var cand in candidates)
            {
                foreach (var s in sprites)
                {
                    if (usedNames.Contains(s.name))
                    {
                        continue;
                    }

                    if (string.Equals(s.name, cand, StringComparison.Ordinal))
                    {
                        return s;
                    }
                }
            }

            foreach (var cand in candidates)
            {
                foreach (var s in sprites)
                {
                    if (usedNames.Contains(s.name))
                    {
                        continue;
                    }

                    if (string.Equals(s.name, cand, StringComparison.OrdinalIgnoreCase))
                    {
                        return s;
                    }
                }
            }

            foreach (var cand in candidates)
            {
                foreach (var s in sprites)
                {
                    if (usedNames.Contains(s.name))
                    {
                        continue;
                    }

                    if (s.name.IndexOf(cand, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        cand.IndexOf(s.name, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return s;
                    }
                }
            }

            return null;
        }
    }
}
#endif
